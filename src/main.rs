#![windows_subsystem = "windows"]
mod audio;
mod bar;
mod config;
mod launch;
mod media;
mod shell;
mod studio;
mod tray;

use std::{env, os::windows::process::CommandExt, path::PathBuf, process::Command};
use windows_sys::Win32::System::Threading::CREATE_NO_WINDOW;

type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;

//从程序所在目录加载随附的桌面界面和媒体组件。
fn component(name: &str) -> Result<Command> {
    let path: PathBuf = env::current_exe()?.with_file_name("bin").join(name);
    if !path.is_file() {
        return Err(format!("缺少组件：{}", path.display()).into());
    }
    let mut cmd = Command::new(path);
    cmd.creation_flags(CREATE_NO_WINDOW);
    Ok(cmd)
}

//导出任务不创建系统托盘。
fn main() {
    let args: Vec<_> = env::args().skip(1).collect();
    if args.first().is_some_and(|a| a == "--export") {
        if let Err(error) = media::export(&args[1..]) {
            eprintln!("{error}");
            std::process::exit(1);
        }
    } else if let Err(error) = shell::run() {
        tray::alert(&error.to_string());
    }
}
