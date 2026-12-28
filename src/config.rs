use crate::Result;
use std::{env, io::ErrorKind};
use winreg::{enums::*, RegKey};

const RUN: &str = r"Software\Microsoft\Windows\CurrentVersion\Run";
const SETTINGS: &str = r"Software\QingFrame";

//高字节是 Windows 组合键修饰符，低字节是虚拟键码。
#[derive(Copy, Clone, PartialEq, Eq)]
pub struct Config {
    pub pro: bool,
    pub system: bool,
    pub mic: bool,
    pub startup: bool,
    pub keys: [u32; 3],
}

impl Config {
    //仅首次启动设置默认登录项，后续尊重用户的开关。
    pub fn load() -> Result<Self> {
        let user = RegKey::predef(HKEY_CURRENT_USER);
        let (settings, _) = user.create_subkey(SETTINGS)?;
        match settings.get_value::<String, _>("Options") {
            Ok(value) => {
                let config = Self::parse(&value)?;
                if config.startup {
                    config.startup_entry()?;
                }
                Ok(config)
            }
            Err(e) if e.kind() == ErrorKind::NotFound => {
                let initial = Self {
                    pro: false,
                    system: true,
                    mic: false,
                    startup: true,
                    keys: [0x352, 0x346, 0x353],
                };
                initial.save()?;
                Ok(initial)
            }
            Err(e) => Err(e.into()),
        }
    }

    //主界面与常驻进程共享一小组数字选项。
    pub fn parse(s: &str) -> Result<Self> {
        let values = s
            .split_whitespace()
            .map(str::parse::<u32>)
            .collect::<std::result::Result<Vec<_>, _>>()?;
        let [pro, system, mic, startup, a, b, c] = values[..] else {
            return Err("设置格式有误".into());
        };
        if a == b
            || b == c
            || a == c
            || [a, b, c]
                .iter()
                .any(|k| k >> 8 == 0 || k >> 8 > 7 || k & 255 == 0)
        {
            return Err("请为三个操作选择不同的组合键".into());
        }
        Ok(Self {
            pro: pro != 0,
            system: system != 0,
            mic: mic != 0,
            startup: startup != 0,
            keys: [a, b, c],
        })
    }

    //生成与设置窗口约定的参数。
    pub fn options(self) -> String {
        let [a, b, c] = self.keys;
        format!(
            "{} {} {} {} {a} {b} {c}",
            self.pro as u8, self.system as u8, self.mic as u8, self.startup as u8
        )
    }

    //更新当前用户的登录项，不修改其他应用的启动行为。
    fn startup_entry(&self) -> Result<()> {
        let (run, _) = RegKey::predef(HKEY_CURRENT_USER).create_subkey(RUN)?;
        if self.startup {
            let path = format!("\"{}\" --login", env::current_exe()?.display());
            match run.get_value::<String, _>("QingFrame") {
                Ok(old) if old == path => return Ok(()),
                Err(e) if e.kind() != ErrorKind::NotFound => return Err(e.into()),
                _ => run.set_value("QingFrame", &path)?,
            }
        } else if let Err(e) = run.delete_value("QingFrame") {
            if e.kind() != ErrorKind::NotFound {
                return Err(e.into());
            }
        }
        Ok(())
    }

    //保存录制偏好和快捷键。
    pub fn save(self) -> Result<()> {
        self.startup_entry()?;
        let (settings, _) = RegKey::predef(HKEY_CURRENT_USER).create_subkey(SETTINGS)?;
        settings.set_value("Options", &self.options())?;
        Ok(())
    }
}
