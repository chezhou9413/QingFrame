use crate::{
    component,
    config::Config,
    launch,
    media::{self, Target},
    tray, Result,
};
use std::{
    env, fs,
    io::Read,
    path::PathBuf,
    process::Command,
    sync::atomic::{AtomicBool, Ordering},
    time::{SystemTime, UNIX_EPOCH},
};
use windows_sys::Win32::UI::WindowsAndMessaging::PostMessageW;

//只有本次创建的临时目录可由本次会话清理。
pub struct Session {
    dir: PathBuf,
    fps: u32,
}

impl Session {
    //每次录屏使用独立目录，避免覆盖剪贴板仍在引用的文件。
    fn new(pro: bool) -> Result<Self> {
        let stamp = SystemTime::now().duration_since(UNIX_EPOCH)?.as_nanos();
        let dir = env::temp_dir().join(format!("QingFrame-{}-{stamp}", std::process::id()));
        fs::create_dir(&dir)?;
        Ok(Self {
            dir,
            fps: if pro { 60 } else { 30 },
        })
    }

    //让预览进程持有文件，关闭后再清理。
    pub fn preview(self) -> Result<()> {
        let mut cmd = component("FrameUI.exe")?;
        cmd.arg("preview")
            .arg(self.fps.to_string())
            .current_dir(&self.dir);
        dialog(cmd)?;
        Ok(())
    }
}

impl Drop for Session {
    //清理本次录屏、导出片段及调色板。
    fn drop(&mut self) {
        if let Err(e) = fs::remove_dir_all(&self.dir) {
            tray::alert(&format!("无法清理临时文件 {}：{e}", self.dir.display()));
        }
    }
}

//选择窗口、设置和录制共用的完成消息。
pub enum Reply {
    Closed,
    Options(Config),
    Video(Session),
}

//读完界面进程的输出再等待退出，异常退出时保留诊断信息。
fn dialog(cmd: Command) -> Result<Vec<u8>> {
    let (child, input, mut output) = launch::quiet(cmd)?;
    drop(input);
    let mut output_bytes = Vec::new();
    output.read_to_end(&mut output_bytes)?;
    let status = child.wait()?;
    if !status.success() {
        let detail = String::from_utf8_lossy(&output_bytes);
        return Err(format!("界面异常结束：{status}\n{detail}").into());
    }
    Ok(output_bytes)
}

//用单独的短生命周期进程承载编辑界面。
pub fn perform(
    id: usize,
    cfg: Config,
    mon: usize,
    window: usize,
    stop: &AtomicBool,
) -> Result<Reply> {
    let (target, opts) = if id == 2 {
        (Target::Screen(mon, [0; 4]), [cfg.pro, cfg.system, cfg.mic])
    } else {
        let mut cmd = component("FrameUI.exe")?;
        let mode = match id {
            1 => "select",
            3 => "shot",
            4 => "settings",
            _ => return Err("未知操作".into()),
        };
        cmd.arg(mode)
            .arg(mon.to_string())
            .args(cfg.options().split_whitespace());
        let output = dialog(cmd)?;
        //截图在界面进程内完成复制或保存，识别模型的日志不包含录屏参数。
        if id == 3 {
            return Ok(Reply::Closed);
        }
        let reply = std::str::from_utf8(&output)
            .map_err(|_| "无法读取选区或设置参数")?
            .trim_start_matches('\u{feff}')
            .trim();
        if reply.is_empty() {
            return Ok(Reply::Closed);
        }
        if id == 4 {
            return Ok(Reply::Options(Config::parse(reply)?));
        }
        let n = reply
            .split_whitespace()
            .map(|s| s.parse::<usize>())
            .collect::<std::result::Result<Vec<_>, _>>()
            .map_err(|_| "选区返回值无效")?;
        let [hwnd, l, t, r, b, pro, system, mic] = n[..] else {
            return Err("选区返回值无效".into());
        };
        let source = if hwnd == 0 {
            Target::Screen(mon, [l as _, t as _, r as _, b as _])
        } else {
            Target::Window(hwnd)
        };
        (source, [pro != 0, system != 0, mic != 0])
    };
    if stop.load(Ordering::Acquire) {
        return Ok(Reply::Closed);
    }
    let session = Session::new(opts[0])?;
    unsafe {
        PostMessageW(window as _, tray::STARTING, mon, 0);
    }
    let captured = media::record(target, opts, &session.dir, stop, || unsafe {
        PostMessageW(window as _, tray::READY, 0, 0);
    })?;
    Ok(if captured {
        Reply::Video(session)
    } else {
        Reply::Closed
    })
}
