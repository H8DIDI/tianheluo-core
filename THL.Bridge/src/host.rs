//! 天河落 AI 端口的客户端：读实例登记文件，经本机 TCP 发一行 JSON、收一行 JSON。
use serde_json::{json, Value};
use std::io::{BufRead, BufReader, Write};
use std::net::{SocketAddr, TcpStream};
use std::path::PathBuf;
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::Duration;

pub fn data_dir() -> PathBuf {
    let base = std::env::var_os("THL_APPDATA")
        .or_else(|| std::env::var_os("APPDATA"))
        .map(PathBuf::from)
        .unwrap_or_default();
    base.join("Tianheluo")
}

#[derive(Clone, Debug)]
pub struct Instance {
    pub port: u16,
    pub pid: u32,
    pub token: String,
}

pub fn registered() -> Vec<Instance> {
    let text = std::fs::read_to_string(data_dir().join("mcp-instances.json")).unwrap_or_default();
    let v: Value = serde_json::from_str(text.trim_start_matches('\u{feff}')).unwrap_or(Value::Null);
    let mut out: Vec<Instance> = v
        .as_object()
        .map(|m| {
            m.values()
                .filter_map(|i| {
                    Some(Instance {
                        port: u16::try_from(i.get("port")?.as_u64()?).ok()?,
                        pid: i.get("pid").and_then(Value::as_u64).unwrap_or(0) as u32,
                        token: i.get("token").and_then(Value::as_str).unwrap_or("").to_string(),
                    })
                })
                .collect()
        })
        .unwrap_or_default();
    out.sort_by_key(|i| i.port);
    out.dedup_by_key(|i| i.port);
    out
}

static NEXT_ID: AtomicU64 = AtomicU64::new(1);

/// 发一条指令。read_timeout 要比指令里的 _timeout_ms 长，超时由 Revit 端说了算。
pub fn send(inst: &Instance, method: &str, params: Value, read_timeout: Duration) -> Result<Value, String> {
    let addr = SocketAddr::from(([127, 0, 0, 1], inst.port));
    let mut stream = TcpStream::connect_timeout(&addr, Duration::from_millis(1500))
        .map_err(|e| format!("连不上 127.0.0.1:{}：{e}", inst.port))?;
    stream.set_read_timeout(Some(read_timeout)).ok();
    stream.set_write_timeout(Some(Duration::from_secs(30))).ok();
    let id = NEXT_ID.fetch_add(1, Ordering::Relaxed);
    let mut line = json!({"id": id, "method": method, "params": params, "token": inst.token}).to_string();
    line.push('\n');
    stream.write_all(line.as_bytes()).map_err(|e| format!("发送失败：{e}"))?;
    let mut reply = String::new();
    BufReader::new(stream)
        .read_line(&mut reply)
        .map_err(|e| format!("读取回复失败：{e}"))?;
    if reply.trim().is_empty() {
        return Err("AI 端口返回了空回复（端口可能被停止，或 Revit 已关闭）。".into());
    }
    serde_json::from_str(reply.trim_start_matches('\u{feff}').trim()).map_err(|e| format!("回复不是 JSON：{e}"))
}

/// 存活实例：(实例, ping 结果)
pub fn alive() -> Vec<(Instance, Value)> {
    registered()
        .into_iter()
        .filter_map(|i| {
            let r = send(&i, "ping", json!({}), Duration::from_millis(1500)).ok()?;
            if r.get("ok") != Some(&Value::Bool(true)) {
                return None;
            }
            Some((i, r.get("result").cloned().unwrap_or(Value::Null)))
        })
        .collect()
}
