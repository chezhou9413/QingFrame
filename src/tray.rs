use crate::{config::Config, Result};
use std::ptr::{null, null_mut};
use windows_sys::{
    core::w,
    Win32::{
        Foundation::*,
        Graphics::Gdi::*,
        System::LibraryLoader::GetModuleHandleW,
        UI::{HiDpi::*, Shell::*, WindowsAndMessaging::*},
    },
};

pub const ACTION: u32 = WM_APP + 1;
pub const NOTICE: u32 = WM_APP + 2;
pub const RESULT: u32 = WM_APP + 3;
pub const READY: u32 = WM_APP + 4;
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
        WM_PAINT => paint(h),
        WM_LBUTTONUP => {
            PostMessageW(h, ACTION, 6, 0);
        }
        WM_NCHITTEST => {
            let mut r = RECT::default();
            GetWindowRect(h, &mut r);
            if (l as i16 as i32) < r.right - (r.bottom - r.top) * 2 {
                return HTCAPTION as isize;
            }
            return HTCLIENT as isize;
        }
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

//按当前 DPI 设置圆角状态条；无法排除时仅在托盘显示状态。
pub unsafe fn show(h: HWND, mon: HMONITOR) -> Result<()> {
    let mut mi = MONITORINFO {
        cbSize: size_of::<MONITORINFO>() as _,
        ..Default::default()
    };
    if GetMonitorInfoW(mon, &mut mi) == 0 {
        return Err("所选显示器已断开".into());
    }
    let a = mi.rcWork;
    let unit = GetDpiForSystem() as i32;
    let (width, height) = (unit * 172 / 96, unit * 38 / 96);
    if SetWindowDisplayAffinity(h, WDA_EXCLUDEFROMCAPTURE) == 0 {
        return Err("无法从录屏排除状态条，请用快捷键停止录制。".into());
    }
    SetWindowRgn(
        h,
        CreateRoundRectRgn(0, 0, width + 1, height + 1, height * 2 / 3, height * 2 / 3),
        0,
    );
    SetWindowPos(
        h,
        HWND_TOPMOST,
        a.right - width - 22,
        a.top + 20,
        width,
        height,
        SWP_NOACTIVATE | SWP_SHOWWINDOW,
    );
    Ok(())
}

//用秒级计时更新录制条，待机时没有定时器。
pub unsafe fn caption(h: HWND, text: &str) {
    SetWindowTextW(h, wide(text).as_ptr());
    InvalidateRect(h, null(), 0);
}

//绘制轻量计时条，左侧可拖动，右侧停止。
unsafe fn paint(h: HWND) {
    let mut ps = PAINTSTRUCT::default();
    let dc = BeginPaint(h, &mut ps);
    let mut r = RECT::default();
    GetClientRect(h, &mut r);
    let s = r.bottom;
    let back = CreateSolidBrush(0x342b23);
    FillRect(dc, &r, back);
    DeleteObject(back);
    let dot = CreateSolidBrush(0x6262ff);
    let old = SelectObject(dc, dot);
    let line = SelectObject(dc, GetStockObject(NULL_PEN));
    Ellipse(dc, s / 3, s * 3 / 8, s * 7 / 12, s * 5 / 8);
    SelectObject(dc, line);
    SelectObject(dc, old);
    DeleteObject(dot);
    let font = CreateFontW(
        -s * 36 / 100,
        0,
        0,
        0,
        FW_SEMIBOLD as i32,
        0,
        0,
        0,
        DEFAULT_CHARSET as _,
        0,
        0,
        CLEARTYPE_QUALITY as _,
        0,
        w!("Microsoft YaHei UI"),
    );
    let prev = SelectObject(dc, font);
    SetBkMode(dc, TRANSPARENT as i32);
    SetTextColor(dc, 0xffffff);
    let mut title = [0u16; 40];
    GetWindowTextW(h, title.as_mut_ptr(), 40);
    r.left = s * 3 / 4;
    DrawTextW(
        dc,
        title.as_ptr(),
        -1,
        &mut r,
        DT_LEFT | DT_VCENTER | DT_SINGLELINE,
    );
    r.left = r.right - s * 2;
    SetTextColor(dc, 0xcedfde);
    DrawTextW(
        dc,
        w!("■  停止"),
        -1,
        &mut r,
        DT_CENTER | DT_VCENTER | DT_SINGLELINE,
    );
    SelectObject(dc, prev);
    DeleteObject(font);
    EndPaint(h, &ps);
}
