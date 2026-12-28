use crate::{
    component,
    config::Config,
    media::{self, Target},
    tray, Result,
};
use std::{
    env, fs,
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
        let status = component("FrameUI.exe")?
            .arg("preview")
            .arg(self.fps.to_string())
            .current_dir(&self.dir)
            .status()?;
        if !status.success() {
            return Err(format!("预览进程异常结束：{status}").into());
        }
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

//只接收界面返回的数字参数，不将文字拼接为命令。
fn dialog(mut cmd: Command) -> Result<String> {
    let output = cmd.output()?;
    if !output.status.success() {
        return Err(format!(
            "界面异常结束：{}\n{}",
            output.status,
            String::from_utf8_lossy(&output.stderr)
        )
        .into());
    }
    Ok(String::from_utf8(output.stdout)?
        .trim_start_matches('\u{feff}')
        .trim()
        .to_owned())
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
        let reply = dialog(cmd)?;
        if reply.is_empty() {
            return Ok(Reply::Closed);
        }
        if id == 4 {
            return Ok(Reply::Options(Config::parse(&reply)?));
        }
        let n = reply
            .split_whitespace()
            .map(|s| s.parse::<usize>())
            .collect::<std::result::Result<Vec<_>, _>>()?;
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
    media::record(target, opts, &session.dir, stop, || unsafe {
        PostMessageW(window as _, tray::READY, mon, 0);
    })?;
    Ok(Reply::Video(session))
}
