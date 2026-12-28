use crate::{
    bar,
    config::Config,
    studio::{self, Reply},
    tray, Result,
};
use std::{
    ptr::{null, null_mut},
    sync::{
        atomic::{AtomicBool, Ordering},
        mpsc, Arc,
    },
    thread,
    time::Instant,
};
use windows_sys::{
    core::w,
    Win32::{
        Foundation::*,
        System::Threading::CreateMutexW,
        UI::{Input::KeyboardAndMouse::*, Shell::*, WindowsAndMessaging::*},
    },
};

//同一登录会话只保留一个常驻进程。
pub fn run() -> Result<()> {
    unsafe {
        let lock = CreateMutexW(null(), 0, w!("Local\\QingFrame.Desktop.1"));
        if lock.is_null() {
            return Err(std::io::Error::last_os_error().into());
        }
        if GetLastError() == ERROR_ALREADY_EXISTS {
            let h = FindWindowW(tray::CLASS, null());
            if !h.is_null() && !std::env::args().any(|s| s == "--login") {
                PostMessageW(h, tray::ACTION, 4, 0);
            }
            CloseHandle(lock);
            return Ok(());
        }
        let cfg = Config::load()?;
        let h = tray::create()?;
        tray::icon(h, NIM_ADD, "清帧 · 左键设置，右键录制")?;
        //退出托盘后仍让打开的预览负责收尾，避免临时文件失去清理者。
        thread::scope(|previews| {
            let result = messages(h, cfg, previews);
            for i in 1..=3 {
                UnregisterHotKey(h, i);
            }
            tray::icon(h, NIM_DELETE, "")?;
            DestroyWindow(h);
            CloseHandle(lock);
            result
        })
    }
}

//注册组合键，报告被系统或其他程序占用的键位。
unsafe fn register(h: HWND, cfg: Config) -> Result<()> {
    let mut blocked = Vec::new();
    for (i, &key) in cfg.keys.iter().enumerate() {
        if RegisterHotKey(h, i as i32 + 1, (key >> 8) | MOD_NOREPEAT, key & 255) == 0 {
            blocked.push(tray::shortcut(key));
        }
    }
    if blocked.is_empty() {
        Ok(())
    } else {
        Err(format!(
            "快捷键 {} 不可用，请左键点击清帧托盘图标更换。",
            blocked.join("、")
        )
        .into())
    }
}

//等待操作系统事件，只有录制条可见时才启动计时器。
unsafe fn messages<'scope>(
    h: HWND,
    mut cfg: Config,
    previews: &'scope thread::Scope<'scope, '_>,
) -> Result<()> {
    let restart = RegisterWindowMessageW(w!("TaskbarCreated"));
    let (tx, rx) = mpsc::channel();
    let mut job = 0usize;
    let mut stop = Arc::new(AtomicBool::new(false));
    let mut began = None;
    let mut msg = MSG::default();
    let mut tip = "清帧 · 左键设置，右键录制".to_string();
    if let Err(e) = register(h, cfg) {
        tip = e.to_string();
        tray::icon(h, NIM_MODIFY, &tip)?;
        if !std::env::args().any(|a| a == "--login") {
            tray::alert(&tip);
        }
    }
    loop {
        match GetMessageW(&mut msg, null_mut(), 0, 0) {
            0 => break,
            -1 => return Err(std::io::Error::last_os_error().into()),
            _ => (),
        }
        let recording = matches!(job, 1 | 2);
        match msg.message {
            tray::ACTION | WM_HOTKEY => {
                let mut id = msg.wParam;
                if id == 0 {
                    id = tray::menu(h, cfg, job != 0, recording);
                }
                if job != 0 {
                    if recording && (id == 6 || id == job) && !stop.swap(true, Ordering::AcqRel) {
                        KillTimer(h, 1);
                        began = None;
                        ShowWindow(h, SW_HIDE);
                        tray::icon(h, NIM_MODIFY, "清帧 · 正在结束录制")?;
                    }
                    continue;
                }
                if id == 5 {
                    break;
                }
                if !(1..=4).contains(&id) {
                    continue;
                }
                if id == 4 {
                    for i in 1..=3 {
                        UnregisterHotKey(h, i);
                    }
                }
                job = id;
                stop = Arc::new(AtomicBool::new(false));
                let flag = stop.clone();
                let thread_tx = tx.clone();
                let hand = h as usize;
                let mon = tray::monitor() as usize;
                thread::spawn(move || {
                    let done =
                        studio::perform(id, cfg, mon, hand, &flag).map_err(|e| e.to_string());
                    if thread_tx.send(done).is_ok() {
                        PostMessageW(hand as _, tray::RESULT, 0, 0);
                    }
                });
            }
            tray::STARTING if !stop.load(Ordering::Acquire) => {
                if let Err(e) = bar::show(h, msg.wParam as _) {
                    tray::icon(h, NIM_MODIFY, &format!("清帧 · {e}，请用原快捷键停止"))?;
                }
            }
            tray::READY if !stop.load(Ordering::Acquire) => {
                if IsWindowVisible(h) != 0 {
                    began = Some(Instant::now());
                    tray::icon(h, NIM_MODIFY, "清帧 · 录制中")?;
                    bar::caption(h, "00:00");
                    SetTimer(h, 1, 1000, None);
                }
            }
            WM_TIMER => {
                if let Some(t) = began {
                    let sec = t.elapsed().as_secs();
                    bar::caption(h, &format!("{:02}:{:02}", sec / 60, sec % 60));
                }
            }
            tray::RESULT => {
                KillTimer(h, 1);
                ShowWindow(h, SW_HIDE);
                began = None;
                match rx.recv()? {
                    Ok(Reply::Closed) => (),
                    Ok(Reply::Options(new)) => {
                        if let Err(e) = new.save() {
                            tray::alert(&e.to_string());
                        } else {
                            cfg = new;
                        }
                    }
                    Ok(Reply::Video(session)) => {
                        previews.spawn(move || {
                            if let Err(e) = session.preview() {
                                tray::alert(&e.to_string());
                            }
                        });
                    }
                    Err(e) => tray::alert(&e),
                }
                if job == 4 {
                    tip = match register(h, cfg) {
                        Ok(()) => "清帧 · 左键设置，右键录制".to_string(),
                        Err(e) => {
                            tray::alert(&e.to_string());
                            e.to_string()
                        }
                    };
                }
                tray::icon(h, NIM_MODIFY, &tip)?;
                job = 0;
            }
            m if m == restart => tray::icon(h, NIM_ADD, &tip)?,
            _ => {
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
        }
    }
    Ok(())
}
