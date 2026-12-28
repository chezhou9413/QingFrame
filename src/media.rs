use crate::{
    audio::{clock, Mixer},
    component, Result,
};
use std::{
    io::{BufRead, BufReader, Write},
    path::Path,
    process::{Command, Stdio},
    sync::{atomic::AtomicBool, mpsc},
    thread,
    time::Duration,
};
use windows::Win32::System::Com::{CoInitializeEx, CoUninitialize, COINIT_MULTITHREADED};

//窗口直接交给 WGC，屏幕选区用四边的实际像素裁剪。
pub enum Target {
    Window(usize),
    Screen(usize, [i32; 4]),
}

impl Target {
    //捕获参数只由已选句柄和坐标生成，不使用窗口标题匹配。
    fn source(&self) -> String {
        match *self {
            Self::Window(h) => format!("hwnd={h}:capture_border=1"),
            Self::Screen(h, [l, t, r, b]) => {
                format!("hmonitor={h}:crop_left={l}:crop_top={t}:crop_right={r}:crop_bottom={b}")
            }
        }
    }
}

//日常档使用质量控制的可变码率，专业档给快速滚动保留更多细节。
fn encoder(cmd: &mut Command, pro: bool) {
    cmd.args([
        "-c:v",
        "h264_nvenc",
        "-preset",
        "p4",
        "-tune",
        "hq",
        "-rc",
        "vbr",
        "-b:v",
        "0",
        "-cq",
        if pro { "16" } else { "21" },
        "-maxrate",
        if pro { "60M" } else { "18M" },
        "-g",
        if pro { "120" } else { "60" },
        "-bf",
        "2",
        "-profile:v",
        "high",
        "-c:a",
        "aac",
        "-b:a",
        "160k",
    ]);
}

//为当前采集线程管理 COM 生命周期。
pub fn record(
    target: Target,
    opts: [bool; 3],
    dir: &Path,
    stop: &AtomicBool,
    ready: impl FnOnce(),
) -> Result<()> {
    unsafe {
        CoInitializeEx(None, COINIT_MULTITHREADED).ok()?;
    }
    let result = capture(target, opts, dir, stop, ready);
    unsafe {
        CoUninitialize();
    }
    result
}

//用首帧标记对齐 WASAPI 时钟，音频管道关闭后由编码器完成 MP4 封装。
fn capture(
    target: Target,
    [pro, system, mic]: [bool; 3],
    dir: &Path,
    stop: &AtomicBool,
    ready: impl FnOnce(),
) -> Result<()> {
    let mut mixer = Mixer::new(system, mic)?;
    let fps = if pro { 60 } else { 30 };
    let graph = format!(
        "gfxcapture={}:width=-2:height=-2:max_framerate={fps}:capture_cursor=1:dup_frames=1,\
        metadata=mode=add:key=QF_CLOCK:value=1:enable='eq(n,0)',\
        metadata=mode=print:key=QF_CLOCK:enable='eq(n,0)',fps={fps}[picture]",
        target.source()
    );
    let mut cmd = component("ffmpeg.exe")?;
    cmd.current_dir(dir).args([
        "-hide_banner",
        "-nostdin",
        "-nostats",
        "-loglevel",
        "info",
        "-n",
        "-init_hw_device",
        "d3d11va=nv:,vendor_id=0x10de",
        "-filter_hw_device",
        "nv",
        "-thread_queue_size",
        "64",
        "-probesize",
        "32",
        "-analyzeduration",
        "1",
        "-f",
        "f32le",
        "-ar",
        "48000",
        "-ch_layout",
        "stereo",
        "-i",
        "pipe:0",
        "-filter_complex",
        &graph,
        "-map",
        "[picture]",
        "-map",
        "0:a:0",
        "-af",
        "atrim=start_sample=4096,asetpts=N/SR/TB",
    ]);
    encoder(&mut cmd, pro);
    let mut child = cmd
        .args(["-shortest", "original.mp4"])
        .stdin(Stdio::piped())
        .stderr(Stdio::piped())
        .stdout(Stdio::null())
        .spawn()?;
    let mut pipe = child.stdin.take().unwrap();
    let log = child.stderr.take().unwrap();
    let (tx, rx) = mpsc::sync_channel(1);
    let logs = thread::spawn(move || -> std::io::Result<String> {
        let mut tail = std::collections::VecDeque::new();
        for line in BufReader::new(log).split(b'\n') {
            let bytes = line?;
            let line = String::from_utf8_lossy(&bytes);
            if line.contains("QF_CLOCK=1") {
                if let Ok(time) = clock() {
                    let _ = tx.try_send(time);
                }
            }
            if tail.len() == 16 {
                tail.pop_front();
            }
            tail.push_back(line.into_owned());
        }
        Ok(tail.into_iter().collect::<Vec<_>>().join("\n"))
    });
    //先喂给原始音频解复用器探测数据，这部分会在混音前被精确去掉。
    let start = pipe
        .write_all(&[0u8; 4096 * 8])
        .map_err(|e| e.to_string())
        .and_then(|_| {
            rx.recv_timeout(Duration::from_secs(12))
                .map_err(|_| "未收到首帧，请检查显卡驱动或选中的窗口。".to_owned())
        });
    let sound: Result<()> = match start {
        Ok(base) => {
            ready();
            mixer.stream(pipe, base, stop)
        }
        Err(e) => {
            drop(pipe);
            if child.try_wait()?.is_none() {
                child.kill()?;
            }
            Err(e.into())
        }
    };
    let status = child.wait()?;
    let log = logs.join().map_err(|_| "无法读取录制日志")??;
    if !status.success() {
        return Err(format!(
            "无法完成录制，请确认所选窗口可捕获，且 NVIDIA 驱动支持 NVENC。\n{log}"
        )
        .into());
    }
    if let Err(err) = sound {
        if !err
            .downcast_ref::<std::io::Error>()
            .is_some_and(|e| e.kind() == std::io::ErrorKind::BrokenPipe)
        {
            return Err(err);
        }
    }
    Ok(())
}

//在预览会话目录中导出，失败时保留可读错误。
fn convert(mut cmd: Command, name: &str) -> Result<()> {
    let out = cmd.arg(name).output()?;
    if !out.status.success() {
        return Err(format!("导出失败：{}", String::from_utf8_lossy(&out.stderr)).into());
    }
    Ok(())
}

//以原片为输入，仅在用户提交编辑时重新编码一次。
pub fn export(args: &[String]) -> Result<()> {
    let [kind, rest @ ..] = args else {
        return Err("缺少格式".into());
    };
    let numbers = rest
        .iter()
        .map(|a| a.parse::<u32>())
        .collect::<std::result::Result<Vec<_>, _>>()?;
    let [id, start, end, x, y, w, h, percent, fps] = numbers[..] else {
        return Err("导出参数不全".into());
    };
    if start >= end || w < 2 || h < 2 || !(50..=400).contains(&percent) || !matches!(fps, 30 | 60) {
        return Err("选区、时长或倍速无效".into());
    }
    let speed = percent as f64 / 100.;
    let input = || -> Result<Command> {
        let mut cmd = component("ffmpeg.exe")?;
        cmd.args([
            "-hide_banner",
            "-loglevel",
            "error",
            "-nostdin",
            "-n",
            "-ss",
            &format!("{:.3}", start as f64 / 1000.),
            "-t",
            &format!("{:.3}", (end - start) as f64 / 1000.),
            "-i",
            "original.mp4",
        ]);
        Ok(cmd)
    };
    let edit = format!("crop={w}:{h}:{x}:{y},setpts=(PTS-STARTPTS)/{speed}");
    match kind.as_str() {
        "video" => {
            let mut cmd = input()?;
            let audio = if speed > 2. {
                format!("atempo=2,atempo={}", speed / 2.)
            } else {
                format!("atempo={speed}")
            };
            cmd.args([
                "-map",
                "0:v:0",
                "-map",
                "0:a:0",
                "-vf",
                &format!("{edit},fps={fps}:round=up,format=yuv420p"),
                "-af",
                &audio,
            ]);
            encoder(&mut cmd, fps == 60);
            convert(cmd, &format!("clip{id}.mp4"))
        }
        "gif" => {
            //先稀疏取样构建全局调色板，避免在内存中缓存整段未压缩画面。
            let size="scale=w='min(960,iw)':h='min(960,ih)':force_original_aspect_ratio=decrease:flags=lanczos";
            let palette = format!("palette{id}.png");
            let mut sample = input()?;
            sample.args([
                "-an",
                "-vf",
                &format!("{edit},fps=4:round=up,{size},palettegen=stats_mode=diff"),
                "-frames:v",
                "1",
                "-update",
                "1",
            ]);
            convert(sample, &palette)?;
            let mut cmd = input()?;
            cmd.args(["-i",&palette,"-filter_complex",&format!("[0:v]{edit},fps=15:round=up,{size}[s];[s][1:v]paletteuse=dither=bayer:bayer_scale=3:diff_mode=rectangle"),
                "-an","-loop","0"]);
            convert(cmd, &format!("clip{id}.gif"))
        }
        _ => Err("未知导出类型".into()),
    }
}
