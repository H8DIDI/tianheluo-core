//! Revit 主线程被弹窗卡住时端口里的指令进不去，这部分从 Revit 进程外面看窗口、点按钮。
use serde_json::{json, Value};

#[cfg(windows)]
mod imp {
    use super::*;
    use windows_sys::Win32::Foundation::{HWND, LPARAM};
    use windows_sys::Win32::UI::Input::KeyboardAndMouse::IsWindowEnabled;
    use windows_sys::Win32::UI::WindowsAndMessaging::*;

    unsafe extern "system" fn collect(h: HWND, l: LPARAM) -> i32 {
        (*(l as *mut Vec<HWND>)).push(h);
        1
    }

    fn top_windows(pid: u32) -> Vec<HWND> {
        let mut all: Vec<HWND> = Vec::new();
        unsafe { EnumWindows(Some(collect), &mut all as *mut _ as LPARAM) };
        all.retain(|&h| {
            let mut p = 0u32;
            unsafe { GetWindowThreadProcessId(h, &mut p) };
            p == pid && unsafe { IsWindowVisible(h) } != 0
        });
        all
    }

    fn children(h: HWND) -> Vec<HWND> {
        let mut all: Vec<HWND> = Vec::new();
        unsafe { EnumChildWindows(h, Some(collect), &mut all as *mut _ as LPARAM) };
        all
    }

    fn text(h: HWND) -> String {
        // 跨进程取控件文字要发 WM_GETTEXT；带超时，免得对方卡住时连接器跟着卡
        let mut buf = [0u16; 1024];
        let mut n: usize = 0;
        let ok = unsafe {
            SendMessageTimeoutW(h, WM_GETTEXT, buf.len(), buf.as_mut_ptr() as LPARAM, SMTO_ABORTIFHUNG, 300, &mut n)
        };
        if ok == 0 {
            return String::new();
        }
        String::from_utf16_lossy(&buf[..n.min(buf.len())])
    }

    fn class(h: HWND) -> String {
        let mut buf = [0u16; 128];
        let n = unsafe { GetClassNameW(h, buf.as_mut_ptr(), buf.len() as i32) };
        String::from_utf16_lossy(&buf[..n.max(0) as usize])
    }

    fn main_window(wins: &[HWND]) -> Option<HWND> {
        wins.iter()
            .copied()
            .filter(|&h| unsafe { GetWindow(h, GW_OWNER) }.is_null() && text(h).contains("Revit"))
            .max_by_key(|&h| text(h).len())
    }

    pub fn inspect(pid: u32) -> Value {
        let wins = top_windows(pid);
        let main = main_window(&wins);
        let blocked = main.map(|h| unsafe { IsWindowEnabled(h) } == 0).unwrap_or(false);
        let dialogs: Vec<Value> = wins
            .iter()
            .copied()
            .filter(|&h| Some(h) != main && !unsafe { GetWindow(h, GW_OWNER) }.is_null() && unsafe { IsWindowEnabled(h) } != 0)
            .filter_map(|h| {
                let title = text(h);
                let mut texts = Vec::new();
                let mut buttons = Vec::new();
                for c in children(h) {
                    let t = text(c);
                    if t.is_empty() || unsafe { IsWindowVisible(c) } == 0 {
                        continue;
                    }
                    if class(c).eq_ignore_ascii_case("button") {
                        buttons.push(t);
                    } else if texts.len() < 20 {
                        texts.push(t);
                    }
                }
                if title.is_empty() && buttons.is_empty() {
                    return None;
                }
                Some(json!({"window": h as usize, "title": title, "texts": texts, "buttons": buttons}))
            })
            .collect();
        json!({
            "revit_window": main.map(text),
            "blocked_by_modal": blocked,
            "dialogs": dialogs,
        })
    }

    pub fn click(pid: u32, window: usize, button: &str) -> Result<String, String> {
        let h = top_windows(pid)
            .into_iter()
            .find(|&h| h as usize == window)
            .ok_or("找不到这个窗口（可能已经关了），重新调用 revit_dialogs。")?;
        if main_window(&top_windows(pid)) == Some(h) {
            return Err("这是 Revit 主窗口，不能在这里点。".into());
        }
        let strip = |s: &str| s.replace('&', "").trim().to_string();
        let want = strip(button);
        for c in children(h) {
            if class(c).eq_ignore_ascii_case("button") && strip(&text(c)) == want {
                unsafe { PostMessageW(c, BM_CLICK, 0, 0) };
                return Ok(format!("已点「{want}」"));
            }
        }
        Err(format!("窗口里没有按钮「{want}」"))
    }

    /// Revit 进程还在（有顶层窗口）
    pub fn alive(pid: u32) -> bool {
        !top_windows(pid).is_empty()
    }

    /// Revit 有时要收到鼠标消息才处理排队的指令（撤销尤其如此）。
    pub fn nudge(pid: u32) {
        if let Some(h) = main_window(&top_windows(pid)) {
            unsafe {
                PostMessageW(h, WM_MOUSEMOVE, 0, 0);
                PostMessageW(h, WM_NULL, 0, 0);
            }
        }
    }
}

#[cfg(windows)]
pub use imp::{alive, click, inspect, nudge};

#[cfg(not(windows))]
pub fn inspect(_pid: u32) -> Value {
    json!({"revit_window": null, "blocked_by_modal": false, "dialogs": []})
}
#[cfg(not(windows))]
pub fn click(_pid: u32, _window: usize, _button: &str) -> Result<String, String> {
    Err("只支持 Windows".into())
}
#[cfg(not(windows))]
pub fn nudge(_pid: u32) {}
#[cfg(not(windows))]
pub fn alive(_pid: u32) -> bool {
    true
}

#[cfg(all(test, windows))]
mod tests {
    use std::time::Duration;
    use windows_sys::Win32::UI::WindowsAndMessaging::*;

    fn w(s: &str) -> Vec<u16> {
        s.encode_utf16().chain([0]).collect()
    }

    /// 开一个假的「Revit 主窗口」和一个模态弹窗，确认能看到、能点掉。
    #[test]
    fn sees_and_clicks_modal_dialog() {
        let ui = std::thread::spawn(|| unsafe {
            let main = CreateWindowExW(
                0, w("STATIC").as_ptr(), w("Autodesk Revit 2025 - test").as_ptr(), WS_OVERLAPPEDWINDOW | WS_VISIBLE,
                0, 0, 400, 300, std::ptr::null_mut(), std::ptr::null_mut(), std::ptr::null_mut(), std::ptr::null(),
            );
            assert!(!main.is_null());
            let r = MessageBoxW(main, w("model has warnings").as_ptr(), w("Warning box").as_ptr(), MB_OKCANCEL);
            DestroyWindow(main);
            r
        });
        let pid = std::process::id();
        let mut seen = serde_json::Value::Null;
        for _ in 0..50 {
            std::thread::sleep(Duration::from_millis(200));
            seen = super::inspect(pid);
            if seen["blocked_by_modal"] == true {
                break;
            }
        }
        assert_eq!(seen["blocked_by_modal"], true, "{seen}");
        let d = seen["dialogs"].as_array().unwrap().iter().find(|d| d["title"] == "Warning box").expect("dialog").clone();
        let buttons: Vec<String> = d["buttons"].as_array().unwrap().iter().map(|b| b.as_str().unwrap().replace('&', "")).collect();
        assert!(buttons.len() == 2, "{d}");
        super::click(pid, d["window"].as_u64().unwrap() as usize, &buttons[1]).unwrap();
        assert_eq!(ui.join().unwrap(), IDCANCEL);
    }
}
