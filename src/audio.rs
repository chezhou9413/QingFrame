use crate::Result;
use std::{
    collections::VecDeque,
    io::Write,
    slice,
    sync::atomic::{AtomicBool, Ordering},
    thread,
    time::Duration,
};
use windows::Win32::{
    Media::Audio::*,
    System::{
        Com::*,
        Performance::{QueryPerformanceCounter, QueryPerformanceFrequency},
    },
};

const RATE: i64 = 48000;
const BLOCK: usize = 480;

//按系统高精度时钟给不同设备的声道对齐时间。
pub fn clock() -> Result<i64> {
    let (mut n, mut hz) = (0, 0);
    unsafe {
        QueryPerformanceFrequency(&mut hz)?;
        QueryPerformanceCounter(&mut n)?;
    }
    Ok((n as i128 * 10_000_000 / hz as i128) as i64)
}

//每个端点使用自己的共享混音格式，只在录制期间持有。
struct Endpoint {
    stream: IAudioClient,
    capture: IAudioCaptureClient,
    channels: usize,
    rate: i64,
    float: bool,
    next: i64,
    frames: VecDeque<[f32; 2]>,
}

impl Endpoint {
    //在默认扬声器上回环采集，麦克风单独打开。
    fn open(devices: &IMMDeviceEnumerator, system: bool) -> Result<Self> {
        unsafe {
            let flow = if system { eRender } else { eCapture };
            let device = devices.GetDefaultAudioEndpoint(flow, eConsole)?;
            let stream: IAudioClient = device.Activate(CLSCTX_ALL, None)?;
            let format = stream.GetMixFormat()?;
            let f = *format;
            let tag = if f.wFormatTag == 0xfffe && f.cbSize >= 22 {
                (*format.cast::<WAVEFORMATEXTENSIBLE>()).SubFormat.data1
            } else {
                f.wFormatTag as u32
            };
            let flags = if system {
                AUDCLNT_STREAMFLAGS_LOOPBACK
            } else {
                0
            };
            let init =
                stream.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 2_000_000, 0, format, None);
            CoTaskMemFree(Some(format.cast()));
            init?;
            let bits = f.wBitsPerSample;
            let channels = f.nChannels as usize;
            if !matches!((tag, bits), (3, 32) | (1, 16)) || channels == 0 || f.nSamplesPerSec == 0 {
                return Err(format!("不支持的音频混音格式 {tag}，{bits} 位").into());
            }
            let capture = stream.GetService::<IAudioCaptureClient>()?;
            Ok(Self {
                stream,
                capture,
                channels,
                rate: f.nSamplesPerSec.into(),
                float: tag == 3,
                next: 0,
                frames: VecDeque::with_capacity(9600),
            })
        }
    }

    //按时间戳补齐静音区间。相邻包的小幅时钟抖动不切断连续音频。
    fn read(&mut self, base: i64, sent: i64, now: i64) -> Result<()> {
        unsafe {
            while self.capture.GetNextPacketSize()? > 0 {
                let (mut data, mut count, mut flags, mut stamp) = (std::ptr::null_mut(), 0, 0, 0);
                self.capture.GetBuffer(
                    &mut data,
                    &mut count,
                    &mut flags,
                    None,
                    Some(&mut stamp),
                )?;
                let n = count as usize;
                let len = (n as i64 * RATE + self.rate / 2) / self.rate;
                let pos = if flags & AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR.0 as u32 != 0 {
                    now - len
                } else {
                    (stamp as i64 - base) * RATE / 10_000_000
                };
                let start = if (pos - self.next).abs() < 48 {
                    self.next
                } else {
                    pos
                };
                self.next = start + len;
                let missing = start - sent - self.frames.len() as i64;
                if missing > RATE {
                    self.capture.ReleaseBuffer(count)?;
                    return Err("音频时间戳异常，设备时钟与系统时钟不一致".into());
                }
                if missing > 0 {
                    self.frames
                        .resize(self.frames.len() + missing as usize, [0.; 2]);
                }
                let silent = flags & AUDCLNT_BUFFERFLAGS_SILENT.0 as u32 != 0;
                let at = |j: usize| -> f32 {
                    if silent {
                        0.
                    } else if self.float {
                        *data.cast::<f32>().add(j)
                    } else {
                        *data.cast::<i16>().add(j) as f32 / 32768.0
                    }
                };
                for i in (-missing).max(0)..len {
                    let p = i * self.rate;
                    let a = (p / RATE) as usize;
                    let b = (a + 1).min(n - 1);
                    let t = (p % RATE) as f32 / RATE as f32;
                    let sample = |c: usize| {
                        let x = at(a * self.channels + c);
                        x + (at(b * self.channels + c) - x) * t
                    };
                    let center = if self.channels >= 6 {
                        sample(2) * 0.707
                    } else {
                        0.
                    };
                    self.frames.push_back([
                        sample(0) + center,
                        sample(1.min(self.channels - 1)) + center,
                    ]);
                }
                self.capture.ReleaseBuffer(count)?;
            }
        }
        Ok(())
    }
}

//音频线程上的 COM 会话。
pub struct Mixer(Vec<Endpoint>);

impl Mixer {
    //未勾选的输入端点不会被打开。
    pub fn new(system: bool, mic: bool) -> Result<Self> {
        let devices: IMMDeviceEnumerator =
            unsafe { CoCreateInstance(&MMDeviceEnumerator, None, CLSCTX_ALL)? };
        let mut inputs = Vec::new();
        if system {
            inputs
                .push(Endpoint::open(&devices, true).map_err(|e| format!("系统内录不可用：{e}"))?);
        }
        if mic {
            inputs.push(
                Endpoint::open(&devices, false)
                    .map_err(|e| format!("麦克风不可用，请检查权限和设备：{e}"))?,
            );
        }
        Ok(Self(inputs))
    }

    //和第一帧共用时钟，静音时仍输出连续音轨，管道关闭即结束封装。
    pub fn stream(&mut self, mut pipe: impl Write, base: i64, stop: &AtomicBool) -> Result<()> {
        for input in &self.0 {
            unsafe {
                input.stream.Start()?;
            }
        }
        let mut sent = 0;
        let gain = if self.0.len() == 2 { 0.72 } else { 1. };
        loop {
            let now = (clock()? - base) * RATE / 10_000_000;
            for input in &mut self.0 {
                input.read(base, sent, now)?;
            }
            let done = stop.load(Ordering::Acquire);
            let until = if done { now.max(2400) } else { now - 2880 };
            while sent + BLOCK as i64 <= until {
                let mut buf = [[0f32; 2]; BLOCK];
                for source in &mut self.0 {
                    for out in &mut buf {
                        if let Some(pair) = source.frames.pop_front() {
                            out[0] += pair[0] * gain;
                            out[1] += pair[1] * gain;
                        }
                    }
                }
                let pcm =
                    unsafe { slice::from_raw_parts(buf.as_ptr().cast::<u8>(), size_of_val(&buf)) };
                pipe.write_all(pcm)?;
                sent += BLOCK as i64;
            }
            if done {
                break;
            }
            thread::sleep(Duration::from_millis(8));
        }
        for input in &self.0 {
            unsafe {
                input.stream.Stop()?;
            }
        }
        Ok(())
    }
}
