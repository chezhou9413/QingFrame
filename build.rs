use std::{env, path::PathBuf, process::Command};

//将程序图标和系统兼容清单嵌入常驻进程。
fn main() {
    for file in ["assets/app.ico", "assets/app.manifest", "assets/app.rc"] {
        println!("cargo:rerun-if-changed={file}");
    }
    let out = PathBuf::from(env::var_os("OUT_DIR").unwrap()).join("app.o");
    let result = Command::new("windres")
        .current_dir("assets")
        .args(["-i", "app.rc", "-O", "coff", "-o"])
        .arg(&out)
        .status()
        .expect("无法调用 windres");
    assert!(result.success(), "打包 Windows 资源失败");
    println!("cargo:rustc-link-arg={}", out.display());
}
