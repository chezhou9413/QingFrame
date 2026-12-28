use crate::{tray, Result};
use std::{io, ptr::null_mut};
use windows_sys::{
    core::w,
    Win32::{
        Foundation::*,
        Graphics::Gdi::*,
        UI::{HiDpi::*, Input::KeyboardAndMouse::*, WindowsAndMessaging::*},
    },
};

//显示前先排除本窗口，准备阶段和录制中都能点停止。
pub unsafe fn show(h: HWND, mon: HMONITOR) -> Result<()> {
    let mut mi = MONITORINFO {
        cbSize: size_of::<MONITORINFO>() as _,
        ..Default::default()
    };
    if GetMonitorInfoW(mon, &mut mi) == 0 {
        return Err("所选显示器已断开".into());
    }
    if SetWindowDisplayAffinity(h, WDA_EXCLUDEFROMCAPTURE) == 0 {
        return Err(format!("无法排除录制条：{}", io::Error::last_os_error()).into());
    }
    let a = mi.rcWork;
    let (mut dx, mut dy) = (0, 0);
    if GetDpiForMonitor(mon, MDT_EFFECTIVE_DPI, &mut dx, &mut dy) < 0 {
        return Err("无法获取显示器缩放比例".into());
    }
    let px = |n: i32| (dx as i32 * n + 48) / 96;
    let (width, height) = (px(174), px(40));
    let region = CreateRoundRectRgn(0, 0, width + 1, height + 1, px(26), px(26));
    if SetWindowRgn(h, region, 0) == 0 {
        DeleteObject(region);
        return Err("无法设置录制条轮廓".into());
    }
    caption(h, "准备中");
    if SetWindowPos(
        h,
        HWND_TOPMOST,
        a.right - width - px(20),
        a.top + px(20),
        width,
        height,
        SWP_NOACTIVATE | SWP_SHOWWINDOW,
    ) == 0
    {
        return Err(io::Error::last_os_error().into());
    }
    Ok(())
}

//只重绘秒数发生变化的状态条。
pub unsafe fn caption(h: HWND, text: &str) {
    SetWindowTextW(h, tray::wide(text).as_ptr());
    InvalidateRect(h, null_mut(), 0);
}

//左侧直接拖动，不进入系统移动窗口的嵌套消息循环，拖动时仍可按快捷键。
pub unsafe fn pointer(h: HWND, msg: u32, pos: LPARAM) {
    let mut r = RECT::default();
    GetClientRect(h, &mut r);
    let x = pos as i16 as i32;
    let y = (pos >> 16) as i16 as i32;
    let button = x >= r.right - 2 * r.bottom && x < r.right && y >= 0 && y < r.bottom;
    let held = GetWindowLongPtrW(h, GWLP_USERDATA);
    match msg {
        WM_LBUTTONDOWN => {
            SetWindowLongPtrW(h, GWLP_USERDATA, if button { -1 } else { pos + 1 });
            SetCapture(h);
        }
        WM_MOUSEMOVE => {
            let cursor = if held == -1 || held == 0 && button {
                IDC_HAND
            } else {
                IDC_SIZEALL
            };
            SetCursor(LoadCursorW(null_mut(), cursor));
            if held > 0 {
                let mut point = POINT::default();
                GetCursorPos(&mut point);
                let origin = held - 1;
                SetWindowPos(
                    h,
                    null_mut(),
                    point.x - origin as i16 as i32,
                    point.y - (origin >> 16) as i16 as i32,
                    0,
                    0,
                    SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOZORDER,
                );
            }
        }
        WM_LBUTTONUP => {
            ReleaseCapture();
            if held == -1 && button {
                PostMessageW(h, tray::ACTION, 6, 0);
            }
        }
        WM_CAPTURECHANGED => {
            SetWindowLongPtrW(h, GWLP_USERDATA, 0);
        }
        _ => (),
    }
}

//深色计时区与红色停止按钮共用一个不抢焦点的原生窗口。
pub unsafe fn paint(h: HWND) {
    let mut ps = PAINTSTRUCT::default();
    let dc = BeginPaint(h, &mut ps);
    let mut r = RECT::default();
    GetClientRect(h, &mut r);
    let s = r.bottom;
    let back = CreateSolidBrush(0x342b23);
    FillRect(dc, &r, back);
    DeleteObject(back);
    let red = CreateSolidBrush(0x4340d3);
    let old = SelectObject(dc, red);
    let line = SelectObject(dc, GetStockObject(NULL_PEN));
    let split = r.right - s * 2;
    Ellipse(dc, s / 3, s * 3 / 8, s * 7 / 12, s * 5 / 8);
    RoundRect(
        dc,
        split,
        s / 8,
        r.right - s / 8,
        s * 7 / 8,
        s * 2 / 5,
        s * 2 / 5,
    );
    SelectObject(dc, GetStockObject(WHITE_BRUSH));
    RoundRect(
        dc,
        split + s * 3 / 10,
        s * 3 / 8,
        split + s * 11 / 20,
        s * 5 / 8,
        s / 12,
        s / 12,
    );
    SelectObject(dc, line);
    SelectObject(dc, old);
    DeleteObject(red);
    let font = CreateFontW(
        -s * 35 / 100,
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
    let mut title = [0u16; 24];
    GetWindowTextW(h, title.as_mut_ptr(), 24);
    let mut timer = r;
    timer.left = s * 3 / 4;
    timer.right = split;
    DrawTextW(
        dc,
        title.as_ptr(),
        -1,
        &mut timer,
        DT_LEFT | DT_VCENTER | DT_SINGLELINE,
    );
    r.left = split + s * 7 / 10;
    DrawTextW(
        dc,
        w!("停止"),
        -1,
        &mut r,
        DT_LEFT | DT_VCENTER | DT_SINGLELINE,
    );
    SelectObject(dc, prev);
    DeleteObject(font);
    EndPaint(h, &ps);
}
