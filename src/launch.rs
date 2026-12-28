use std::{
    ffi::{OsStr, OsString},
    io::{self, pipe, PipeReader, PipeWriter},
    os::windows::{
        ffi::OsStrExt,
        io::{AsRawHandle, FromRawHandle, OwnedHandle},
        process::ExitStatusExt,
    },
    process::{Command, ExitStatus},
    ptr::null,
    sync::Mutex,
};
use windows_sys::Win32::{Foundation::*, System::Threading::*};

//进程启动时禁用系统忙碌光标，不干预用户的鼠标样式。
pub struct Child(OwnedHandle);

//将可执行文件路径和工作目录交给 Windows 的宽字符接口。
fn wide(s: &OsStr) -> Vec<u16> {
    s.encode_wide().chain([0]).collect()
}

//参数仅来自内部的模式名、数字和录制滤镜，不经过命令解释器。
pub fn quiet(cmd: Command) -> io::Result<(Child, PipeWriter, PipeReader)> {
    let program = wide(cmd.get_program());
    let mut line = OsString::from("\"");
    line.push(cmd.get_program());
    line.push("\"");
    for arg in cmd.get_args() {
        line.push(" \"");
        line.push(arg);
        line.push("\"");
    }
    let mut line = wide(&line);
    let dir = cmd.get_current_dir().map(|p| wide(p.as_os_str()));

    //选区与预览可并发启动，子进程只能继承本次的管道端点。
    static START: Mutex<()> = Mutex::new(());
    let _lock = START.lock().unwrap();
    let (input, send) = pipe()?;
    let (receive, output) = pipe()?;
    let startup = STARTUPINFOW {
        cb: size_of::<STARTUPINFOW>() as u32,
        dwFlags: STARTF_FORCEOFFFEEDBACK | STARTF_USESTDHANDLES,
        hStdInput: input.as_raw_handle(),
        hStdOutput: output.as_raw_handle(),
        hStdError: output.as_raw_handle(),
        ..Default::default()
    };
    let mut info = PROCESS_INFORMATION::default();
    unsafe {
        for handle in [startup.hStdInput, startup.hStdOutput] {
            if SetHandleInformation(handle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT) == 0 {
                return Err(io::Error::last_os_error());
            }
        }
        if CreateProcessW(
            program.as_ptr(),
            line.as_mut_ptr(),
            null(),
            null(),
            1,
            CREATE_NO_WINDOW,
            null(),
            dir.as_ref().map_or(null(), |d| d.as_ptr()),
            &startup,
            &mut info,
        ) == 0
        {
            return Err(io::Error::last_os_error());
        }
        CloseHandle(info.hThread);
        Ok((
            Child(OwnedHandle::from_raw_handle(info.hProcess)),
            send,
            receive,
        ))
    }
}

impl Child {
    //等待界面关闭或编码器完成封装。
    pub fn wait(self) -> io::Result<ExitStatus> {
        let process = self.0.as_raw_handle();
        let mut code = 0;
        unsafe {
            if WaitForSingleObject(process, INFINITE) == WAIT_FAILED
                || GetExitCodeProcess(process, &mut code) == 0
            {
                return Err(io::Error::last_os_error());
            }
        }
        Ok(ExitStatus::from_raw(code))
    }

    //只在等待首帧时取消，录制开始后正常关闭音频管道以保留视频。
    pub fn cancel(&self) -> io::Result<()> {
        let process = self.0.as_raw_handle();
        unsafe {
            if TerminateProcess(process, 1) == 0 {
                let err = io::Error::last_os_error();
                if WaitForSingleObject(process, 0) != WAIT_OBJECT_0 {
                    return Err(err);
                }
            }
        }
        Ok(())
    }
}
