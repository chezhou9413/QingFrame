use crate::{bar, config::Config, Result};
use std::ptr::{null, null_mut};
use windows_sys::{
    core::w,
    Win32::{
        Foundation::*,
        Graphics::Gdi::*,
        System::LibraryLoader::GetModuleHandleW,
        UI::{Shell::*, WindowsAndMessaging::*},
    },
};

pub const ACTION: u32 = WM_APP + 1;
pub const NOTICE: u32 = WM_APP + 2;
pub const RESULT: u32 = WM_APP + 3;
pub const READY: u32 = WM_APP + 4;
pub const STARTING: u32 = WM_APP + 5;
pub const CLASS: *const u16 = w!("QingFrameTray.1");

//生成 Windows 字符串。
pub fn wide(t: &str) -> Vec<u16> {
    t.encode_utf16().chain([0]).collect()
}

//只在需要用户处理错误时弹出提示。
pub fn alert(text: &str) {
    unsafe {
        MessageBoxW(
            null_mut(),
            wide(text).as_ptr(),
            w!("清帧"),
            MB_OK | MB_ICONWARNING | MB_SETFOREGROUND,
        );
    }
}

//系统托盘点击和悬浮停止按钮交给主消息循环。
unsafe extern "system" fn window(h: HWND, msg: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    match msg {
        NOTICE => {
            let id = match l as u32 {
                WM_LBUTTONUP => 4,
                WM_RBUTTONUP => 0,
                _ => return 0,
            };
            PostMessageW(h, ACTION, id, 0);
        }
        WM_CLOSE => {
            PostMessageW(h, ACTION, 5, 0);
        }
        WM_PAINT => bar::paint(h),
        WM_LBUTTONDOWN | WM_LBUTTONUP | WM_MOUSEMOVE | WM_CAPTURECHANGED => bar::pointer(h, msg, l),
        _ => return DefWindowProcW(h, msg, w, l),
    }
    0
}

//创建常驻消息窗口；只在录制时显示，禁止进入录制画面。
pub unsafe fn create() -> Result<HWND> {
    let instance = GetModuleHandleW(null());
    let wc = WNDCLASSW {
        lpfnWndProc: Some(window),
        hInstance: instance,
        hCursor: LoadCursorW(null_mut(), IDC_ARROW),
        lpszClassName: CLASS,
        ..Default::default()
    };
    if RegisterClassW(&wc) == 0 {
        return Err(std::io::Error::last_os_error().into());
    }
    let h = CreateWindowExW(
        WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE,
        CLASS,
        w!("清帧"),
        WS_POPUP,
        0,
        0,
        1,
        1,
        null_mut(),
        null_mut(),
        instance,
        null(),
    );
    if h.is_null() {
        return Err(std::io::Error::last_os_error().into());
    }
    Ok(h)
}

//任务栏重启后也沿用相同标识。
pub unsafe fn icon(h: HWND, action: u32, text: &str) -> Result<()> {
    let mut data = NOTIFYICONDATAW {
        cbSize: size_of::<NOTIFYICONDATAW>() as u32,
        hWnd: h,
        uID: 1,
        uFlags: NIF_MESSAGE | NIF_ICON | NIF_TIP,
        uCallbackMessage: NOTICE,
        hIcon: LoadIconW(GetModuleHandleW(null()), 1usize as _),
        ..Default::default()
    };
    for (c, a) in data.szTip.iter_mut().zip(text.encode_utf16()) {
        *c = a;
    }
    if Shell_NotifyIconW(action, &data) == 0 && action == NIM_ADD {
        return Err("系统托盘图标创建失败。".into());
    }
    Ok(())
}

//格式化可更改的键位名称。
pub fn shortcut(key: u32) -> String {
    let mut result = String::new();
    for (flag, name) in [(2, "Ctrl+"), (1, "Alt+"), (4, "Shift+")] {
        if key >> 8 & flag != 0 {
            result.push_str(name)
        }
    }
    let v = key & 255;
    if (112..=135).contains(&v) {
        result += &format!("F{}", v - 111);
    } else {
        result.push(v as u8 as char);
    }
    result
}

//快捷菜单只列出当前可用的操作。
pub unsafe fn menu(h: HWND, cfg: Config, busy: bool, recording: bool) -> usize {
    let p = CreatePopupMenu();
    let mut at = POINT::default();
    GetCursorPos(&mut at);
    if recording {
        AppendMenuW(p, MF_STRING, 6, w!("停止录制"));
    } else if !busy {
        for (i, name) in ["选区录屏", "全屏录屏", "区域截图"].iter().enumerate() {
            let text = format!("{}\t{}", name, shortcut(cfg.keys[i]));
            AppendMenuW(p, MF_STRING, i + 1, wide(&text).as_ptr());
        }
        AppendMenuW(p, MF_SEPARATOR, 0, null());
        AppendMenuW(p, MF_STRING, 4, w!("设置与快捷键…"));
    } else {
        AppendMenuW(p, MF_GRAYED, 0, w!("正在处理…"));
    }
    AppendMenuW(p, MF_SEPARATOR, 0, null());
    AppendMenuW(
        p,
        if busy { MF_GRAYED } else { MF_STRING },
        5,
        w!("退出清帧"),
    );
    SetForegroundWindow(h);
    let choice = TrackPopupMenu(p, TPM_RETURNCMD | TPM_RIGHTBUTTON, at.x, at.y, 0, h, null());
    PostMessageW(h, WM_NULL, 0, 0);
    DestroyMenu(p);
    choice as usize
}

//全屏录制跟随快捷键触发时的光标所在显示器。
pub unsafe fn monitor() -> HMONITOR {
    let mut pt = POINT::default();
    GetCursorPos(&mut pt);
    MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST)
}
