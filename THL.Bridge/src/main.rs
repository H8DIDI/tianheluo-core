//! 天河落 AI 端口连接器（MCP, stdio）。不监听任何网络端口，只连本机 127.0.0.1。
mod host;
mod win;

use host::Instance;
use serde_json::{json, Map, Value};
use std::collections::HashMap;
use std::io::{BufRead, Write};
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Arc, Condvar, Mutex};
use std::time::{Duration, Instant};

const HARNESS: &str = include_str!("harness.py");
const HOST_TOOLS: &str = include_str!("host_tools.json");
/// 单次调用最多等这么久就先返回任务号，免得 AI 客户端自己超时
const DEFAULT_WAIT: u64 = 40;
const DEFAULT_TIMEOUT: u64 = 600;
const MAX_TEXT: usize = 40_000;
/// 查构件超过这个数就先给汇总
const SUMMARY_OVER: u64 = 40;
const MAX_GROUPS: usize = 80;

struct Job {
    method: String,
    pid: u32,
    started: Instant,
    marker: Option<PathBuf>,
    done: Mutex<Option<Result<Value, String>>>,
    cv: Condvar,
    /// 已经把任务号告诉过 AI：之后做完了要顺带告诉它
    announced: AtomicBool,
}

#[derive(Default)]
struct State {
    selected: Mutex<Option<u16>>,
    jobs: Mutex<HashMap<String, Arc<Job>>>,
    outputs: Mutex<HashMap<String, String>>,
    seq: AtomicU64,
}

impl State {
    fn next(&self, prefix: &str) -> String {
        format!("{prefix}{}-{}", std::process::id(), self.seq.fetch_add(1, Ordering::Relaxed) + 1)
    }

    fn instance(&self) -> Result<Instance, String> {
        let alive = host::alive();
        let want = *self.selected.lock().unwrap();
        if let Some(port) = want {
            return alive
                .into_iter()
                .map(|a| a.0)
                .find(|i| i.port == port)
                .ok_or_else(|| format!("选定的实例（端口 {port}）已经不在了，用 revit_list_instances 看现有的。"));
        }
        match alive.len() {
            0 => Err("没有连上任何 Revit。请让用户打开 Revit，点「天河落 → AI 端口 → 启动 AI 端口」。".into()),
            1 => Ok(alive.into_iter().next().unwrap().0),
            _ => Err(format!(
                "开着多个 Revit，先用 revit_select_instance 选一个：{}",
                Value::from(alive.into_iter().map(|a| a.1).collect::<Vec<_>>())
            )),
        }
    }

    fn start(&self, method: &str, mut params: Value, timeout_s: u64, marker: Option<PathBuf>) -> Result<(String, Arc<Job>), String> {
        let inst = self.instance()?;
        params["_timeout_ms"] = json!(timeout_s * 1000);
        let job = Arc::new(Job {
            method: method.into(),
            pid: inst.pid,
            started: Instant::now(),
            marker,
            done: Mutex::new(None),
            cv: Condvar::new(),
            announced: AtomicBool::new(false),
        });
        // 脚本任务用结果文件名当任务号，连接器重启后凭它还能取到结果
        let id = match job.marker.as_ref().and_then(|m| m.file_name()) {
            Some(n) => n.to_string_lossy().into_owned(),
            None => self.next("job"),
        };
        self.jobs.lock().unwrap().insert(id.clone(), job.clone());
        let (j, m) = (job.clone(), method.to_string());
        std::thread::spawn(move || {
            let r = host::send(&inst, &m, params, Duration::from_secs(timeout_s + 15));
            *j.done.lock().unwrap() = Some(r);
            j.cv.notify_all();
        });
        Ok((id, job))
    }

    /// 等任务；没做完就返回现状（含 Revit 弹窗）
    fn wait(&self, id: &str, job: &Job, wait_s: u64) -> Outcome {
        let deadline = Instant::now() + Duration::from_secs(wait_s);
        let mut done = job.done.lock().unwrap();
        let mut blocked = 0;
        loop {
            if job.finished(done.clone()).is_some() {
                break;
            }
            let now = Instant::now();
            if now >= deadline {
                break;
            }
            let step = (deadline - now).min(Duration::from_millis(1000));
            done = job.cv.wait_timeout(done, step).unwrap().0;
            if job.finished(done.clone()).is_none() {
                // 连续几秒都被弹窗卡住就提前返回告诉 AI；一闪而过的进度窗不算
                blocked = if win::inspect(job.pid)["blocked_by_modal"] == true { blocked + 1 } else { 0 };
                if blocked >= 3 {
                    break;
                }
                win::nudge(job.pid);
            }
        }
        let got = done.clone();
        drop(done);
        match job.finished(got) {
            Some(r) => {
                self.jobs.lock().unwrap().remove(id);
                job.clean();
                Outcome::Done(r)
            }
            None => {
                job.announced.store(true, Ordering::Relaxed);
                let started = job.marker.as_ref().map(|m| m.with_extension("started").exists());
                Outcome::Running(json!({
                    "job_id": id,
                    "status": match started { Some(true) => "正在执行", Some(false) => "排队中（Revit 还没空下来）", None => "未完成" },
                    "method": job.method,
                    "seconds": job.started.elapsed().as_secs(),
                    "revit": win::inspect(job.pid),
                    "next": "用 revit_job_result 继续等；被弹窗卡住用 revit_dialog_click；不要重发同一条指令。Revit 在命令或点选状态时指令会排队，要用户按 Esc。",
                }))
            }
        }
    }
}

impl Job {
    /// 最终结果。端口那边超时或断线、但脚本已经开跑时不算结束，等它写结果文件。
    fn finished(&self, got: Option<Result<Value, String>>) -> Option<Result<Value, String>> {
        let Some(m) = &self.marker else { return got };
        let lost = match &got {
            Some(Ok(r)) => r["error"]["code"] == -32001,
            Some(Err(_)) => true,
            None => false,
        };
        if !lost {
            return got;
        }
        if let Some(saved) = read_saved(m) {
            return Some(Ok(saved));
        }
        // 脚本开跑了、Revit 还在：继续等结果文件
        if m.with_extension("started").exists() && win::alive(self.pid) {
            return None;
        }
        got
    }

    fn clean(&self) {
        if let Some(m) = &self.marker {
            clean_marker(m);
        }
    }
}

/// 脚本外壳写下的结果，包成端口回复的样子
fn read_saved(marker: &std::path::Path) -> Option<Value> {
    let text = std::fs::read_to_string(marker.with_extension("result")).ok()?;
    let out: Value = serde_json::from_str(&text).ok()?;
    Some(json!({"ok": true, "result": {"result": out, "stdout": "", "stderr": ""}}))
}

fn clean_marker(m: &std::path::Path) {
    for ext in ["started", "cancel", "result"] {
        let _ = std::fs::remove_file(m.with_extension(ext));
    }
}

/// 超过一天的结果和预览图删掉
fn sweep_old() {
    let Ok(entries) = std::fs::read_dir(host::data_dir().join("bridge-jobs")) else { return };
    for e in entries.flatten() {
        let old = e.metadata().and_then(|m| m.modified()).ok().and_then(|t| t.elapsed().ok());
        if old.is_some_and(|a| a > Duration::from_secs(24 * 3600)) {
            let _ = if e.path().is_dir() { std::fs::remove_dir_all(e.path()) } else { std::fs::remove_file(e.path()) };
        }
    }
}

enum Outcome {
    Done(Result<Value, String>),
    Running(Value),
}

/// 工具返回：若干内容块 + 是否出错
struct Reply {
    content: Vec<Value>,
    is_error: bool,
}

impl State {
    fn text(&self, v: &Value, is_error: bool) -> Reply {
        let s = match v {
            Value::String(s) => s.clone(),
            _ => serde_json::to_string(v).unwrap_or_default(),
        };
        let s = if s.chars().count() > MAX_TEXT {
            let id = self.next("out");
            let total = s.chars().count();
            let head: String = s.chars().take(MAX_TEXT).collect();
            self.outputs.lock().unwrap().insert(id.clone(), s);
            format!("{head}\n…（已截断，共 {total} 字符。用 revit_read_output(output_id=\"{id}\", offset={MAX_TEXT}) 继续读）")
        } else {
            s
        };
        Reply { content: vec![json!({"type": "text", "text": s})], is_error }
    }

    fn err(&self, msg: impl Into<String>) -> Reply {
        self.text(&Value::String(msg.into()), true)
    }

    /// 端口回复 → 结果；revitWarnings 原样带上
    fn unwrap_host(resp: Value) -> Result<Value, String> {
        if resp.get("ok") != Some(&Value::Bool(true)) {
            let e = &resp["error"];
            return Err(format!(
                "Revit 执行失败 [{}]: {}",
                e["code"],
                e["message"].as_str().unwrap_or("未知错误")
            ));
        }
        let mut result = resp.get("result").cloned().unwrap_or(Value::Null);
        if let Some(w) = resp.get("revitWarnings") {
            if result.is_object() {
                result["revitWarnings"] = w.clone();
            } else {
                result = json!({"result": result, "revitWarnings": w});
            }
        }
        Ok(result)
    }

    fn finish(&self, o: Outcome) -> Reply {
        match o {
            Outcome::Running(v) => self.text(&v, false),
            Outcome::Done(r) => match r.and_then(Self::unwrap_host) {
                Err(e) => self.err(e),
                Ok(v) => {
                    // 脚本类结果：host 包了一层 {result, stdout, stderr}
                    if let Some(inner) = v.get("result").filter(|i| i.get("elapsed_ms").is_some()) {
                        let mut out = inner.clone();
                        for k in ["stdout", "stderr"] {
                            if v[k].as_str().is_some_and(|s| !s.is_empty()) {
                                out[k] = v[k].clone();
                            }
                        }
                        let failed = out["ok"] != true;
                        let shots: Vec<PathBuf> = out
                            .as_object_mut()
                            .and_then(|o| o.remove("preview"))
                            .and_then(|p| serde_json::from_value::<Vec<String>>(p).ok())
                            .unwrap_or_default()
                            .into_iter()
                            .map(PathBuf::from)
                            .collect();
                        let mut reply = self.text(&out, failed);
                        for (label, path) in ["改之前：", "改之后（已回滚，模型没变）："].iter().zip(&shots) {
                            if let Some(img) = image_block(path) {
                                reply.content.push(json!({"type": "text", "text": label}));
                                reply.content.push(img);
                            }
                            if let Some(dir) = path.parent() {
                                let _ = std::fs::remove_dir_all(dir);
                            }
                        }
                        return reply;
                    }
                    let mut reply = self.text(&v, false);
                    if let Some(img) = v.get("imagePath").and_then(Value::as_str) {
                        reply.content.extend(image_block(std::path::Path::new(img)));
                    }
                    reply
                }
            },
        }
    }

    fn run_script(&self, code: &str, args: &Map<String, Value>) -> Reply {
        let wait = args.get("wait_seconds").and_then(Value::as_u64).unwrap_or(DEFAULT_WAIT).min(55);
        let timeout = args.get("timeout_seconds").and_then(Value::as_u64).unwrap_or(DEFAULT_TIMEOUT).clamp(5, 3600);
        let dir = host::data_dir().join("bridge-jobs");
        let _ = std::fs::create_dir_all(&dir);
        let marker = dir.join(self.next("s"));
        let mut p = json!({
            "code": code,
            "args": args.get("args").cloned().unwrap_or_else(|| json!({})),
            "job_file": marker.to_string_lossy(),
        });
        for k in ["single_undo", "dry_run", "preview", "preview_view_id", "dialogs", "undo_name"] {
            if let Some(v) = args.get(k).filter(|v| !v.is_null()) {
                p[k] = v.clone();
            }
        }
        match self.start("revit_run_python", json!({"code": HARNESS, "args": p}), timeout, Some(marker)) {
            Ok((id, job)) => {
                let o = self.wait(&id, &job, wait);
                self.finish(o)
            }
            Err(e) => self.err(e),
        }
    }

    fn status(&self) -> Reply {
        let alive = host::alive();
        if alive.is_empty() {
            return self.text(&json!({"connected": false, "hint": "让用户打开 Revit，点「天河落 → AI 端口 → 启动 AI 端口」。", "registered": host::registered().len()}), false);
        }
        let list: Vec<Value> = alive
            .into_iter()
            .map(|(i, mut info)| {
                let t = Instant::now();
                let probe = host::send(&i, "get_project_overview", json!({"_timeout_ms": 4000}), Duration::from_secs(8));
                let free = probe.map(|r| r["ok"] == true).unwrap_or(false);
                info["main_thread_free"] = json!(free);
                if free {
                    info["round_trip_ms"] = json!(t.elapsed().as_millis() as u64);
                }
                info["windows"] = win::inspect(i.pid);
                info
            })
            .collect();
        self.text(&json!({"connected": true, "instances": list}), false)
    }

    /// 之前给过任务号、现在做完了但还没取的，跟着这次回复一起带回去
    fn append_finished(&self, reply: &mut Reply) {
        let ready: Vec<(String, Arc<Job>, Result<Value, String>)> = {
            let mut jobs = self.jobs.lock().unwrap();
            let ready: Vec<_> = jobs
                .iter()
                .filter(|(_, j)| j.announced.load(Ordering::Relaxed))
                .filter_map(|(id, j)| {
                    let got = j.done.lock().unwrap().clone();
                    j.finished(got).map(|r| (id.clone(), j.clone(), r))
                })
                .take(2)
                .collect();
            for (id, _, _) in &ready {
                jobs.remove(id);
            }
            ready
        };
        for (id, job, r) in ready {
            job.clean();
            reply.content.push(json!({"type": "text", "text": format!("—— 之前的任务 {id}（{}）已经做完，结果如下 ——", job.method)}));
            reply.content.extend(self.finish(Outcome::Done(r)).content);
        }
    }

    /// 构件多时先给数量和类型汇总，省得几百条明细塞满对话
    fn query(&self, args: &Map<String, Value>) -> Reply {
        let wants_detail = args.get("detail").and_then(Value::as_str) == Some("full")
            || ["include_parameters", "include_geometry", "limit"].iter().any(|k| args.get(*k).is_some_and(|v| !v.is_null()));
        if wants_detail {
            return self.host_tool("revit_query_elements", args);
        }
        let mut light = args.clone();
        light.insert("include_geometry".into(), json!(false));
        light.insert("limit".into(), json!(2000));
        let outcome = self.raw_host_tool("revit_query_elements", &light);
        match outcome {
            Ok(Outcome::Done(Ok(resp))) if resp["ok"] == true && resp["result"]["totalMatched"].as_u64().is_some_and(|n| n > SUMMARY_OVER) => {
                self.text(&summarize(&resp["result"]), false)
            }
            // 数量少：按原样带位置再查一次
            Ok(Outcome::Done(Ok(resp))) if resp["ok"] == true => self.host_tool("revit_query_elements", args),
            Ok(o) => self.finish(o),
            Err(e) => self.err(e),
        }
    }

    fn call(&self, name: &str, args: &Map<String, Value>) -> Reply {
        let s = |k: &str| args.get(k).and_then(Value::as_str);
        let u = |k: &str| args.get(k).and_then(Value::as_u64);
        match name {
            "revit_status" => self.status(),
            "revit_query_elements" => self.query(args),
            "revit_list_instances" => self.text(&json!({"instances": host::alive().into_iter().map(|a| a.1).collect::<Vec<_>>()}), false),
            "revit_select_instance" => {
                let found = host::alive().into_iter().find(|(i, info)| {
                    u("port").map_or(true, |p| p == i.port as u64)
                        && s("revit_year").map_or(true, |y| info["revitYear"].as_str() == Some(y))
                        && s("doc_contains").map_or(true, |d| {
                            info["docTitle"].as_str().unwrap_or("").to_lowercase().contains(&d.to_lowercase())
                        })
                });
                match found {
                    Some((i, info)) => {
                        *self.selected.lock().unwrap() = Some(i.port);
                        self.text(&info, false)
                    }
                    None => self.err("没有匹配的实例，用 revit_list_instances 看现有的。"),
                }
            }
            "revit_run_python" => match (s("code"), s("code_file")) {
                (Some(c), None) => self.run_script(c, args),
                (None, Some(f)) => match std::fs::read_to_string(f) {
                    Ok(c) => self.run_script(c.trim_start_matches('\u{feff}'), args),
                    Err(e) => self.err(format!("读不了脚本文件 {f}：{e}")),
                },
                _ => self.err("code 和 code_file 二选一。"),
            },
            "revit_undo" => {
                let pid = match self.instance() {
                    Ok(i) => i.pid,
                    Err(e) => return self.err(e),
                };
                let mut m = Map::new();
                m.insert("single_undo".into(), Value::Bool(false));
                let r = self.run_script(
                    "uiapp.PostCommand(UI.RevitCommandId.LookupPostableCommandId(UI.PostableCommand.Undo))\nresult = u'已发出撤销'",
                    &m,
                );
                // 撤销要等 Revit 收到鼠标消息才执行
                for _ in 0..3 {
                    std::thread::sleep(Duration::from_millis(200));
                    win::nudge(pid);
                }
                r
            }
            "revit_job_result" => {
                let id = s("job_id").unwrap_or("");
                let job = self.jobs.lock().unwrap().get(id).cloned();
                match job {
                    Some(j) => {
                        let o = self.wait(id, &j, u("wait_seconds").unwrap_or(DEFAULT_WAIT).min(55));
                        self.finish(o)
                    }
                    None => {
                        let m = host::data_dir().join("bridge-jobs").join(id);
                        match read_saved(&m).filter(|_| !id.is_empty() && !id.contains(['/', '\\', '.'])) {
                            Some(r) => {
                                clean_marker(&m);
                                self.finish(Outcome::Done(Ok(r)))
                            }
                            None => self.err("没有这个任务（已经取过结果，或脚本没跑到结束）。先查询模型确认有没有执行。"),
                        }
                    }
                }
            }
            "revit_job_cancel" => {
                let id = s("job_id").unwrap_or("");
                let job = self.jobs.lock().unwrap().get(id).cloned();
                match job.and_then(|j| j.marker.clone()) {
                    Some(m) if m.with_extension("started").exists() => self.err("脚本已经在执行，停不下来；等它结束后需要的话用 revit_undo。"),
                    Some(m) => match std::fs::write(m.with_extension("cancel"), "1") {
                        Ok(()) => self.text(&json!("已取消：排到它时不会执行。"), false),
                        Err(e) => self.err(format!("取消失败：{e}")),
                    },
                    None => self.err("只有 revit_run_python 的排队任务能取消。"),
                }
            }
            "revit_dialogs" | "revit_dialog_click" => {
                let pid = match self.instance() {
                    Ok(i) => i.pid,
                    Err(e) => return self.err(e),
                };
                if name == "revit_dialogs" {
                    return self.text(&win::inspect(pid), false);
                }
                match (u("window"), s("button")) {
                    (Some(w), Some(b)) => match win::click(pid, w as usize, b) {
                        Ok(m) => self.text(&json!(m), false),
                        Err(e) => self.err(e),
                    },
                    _ => self.err("需要 window 和 button（来自 revit_dialogs）。"),
                }
            }
            "revit_read_output" => {
                let id = s("output_id").unwrap_or("");
                let off = u("offset").unwrap_or(0) as usize;
                match self.outputs.lock().unwrap().get(id) {
                    Some(t) => {
                        let part: String = t.chars().skip(off).take(MAX_TEXT).collect();
                        Reply { content: vec![json!({"type": "text", "text": part})], is_error: false }
                    }
                    None => self.err("没有这个 output_id。"),
                }
            }
            _ => self.host_tool(name, args),
        }
    }

    fn raw_host_tool(&self, name: &str, args: &Map<String, Value>) -> Result<Outcome, String> {
        let table: Vec<Value> = serde_json::from_str(HOST_TOOLS).expect("host_tools.json");
        let tool = table.iter().find(|t| t["name"] == name).ok_or_else(|| format!("没有工具 {name}"))?;
        let mut params = tool["defaults"].as_object().cloned().unwrap_or_default();
        for (k, v) in args {
            if let Some(hk) = tool["keys"][k].as_str() {
                if !v.is_null() {
                    params.insert(hk.to_string(), v.clone());
                }
            }
        }
        if name == "revit_export_view_image" && !params.contains_key("pixelSize") {
            params.insert("pixelSize".into(), json!(1200));
        }
        let method = tool["method"].as_str().unwrap_or("");
        let (id, job) = self.start(method, Value::Object(params), DEFAULT_TIMEOUT, None)?;
        Ok(self.wait(&id, &job, DEFAULT_WAIT))
    }

    fn host_tool(&self, name: &str, args: &Map<String, Value>) -> Reply {
        match self.raw_host_tool(name, args) {
            Ok(o) => self.finish(o),
            Err(e) => self.err(e),
        }
    }
}

fn summarize(result: &Value) -> Value {
    let mut groups: Vec<(String, u64, Vec<Value>)> = Vec::new();
    let mut index: HashMap<String, usize> = HashMap::new();
    let empty = Vec::new();
    let elements = result["elements"].as_array().unwrap_or(&empty);
    for e in elements {
        let key = ["category", "family", "type", "level"].map(|k| e[k].as_str().unwrap_or("")).join(" | ");
        let at = *index.entry(key.clone()).or_insert_with(|| {
            groups.push((key, 0, Vec::new()));
            groups.len() - 1
        });
        groups[at].1 += 1;
        if groups[at].2.len() < 10 {
            groups[at].2.push(e["id"].clone());
        }
    }
    groups.sort_by(|a, b| b.1.cmp(&a.1));
    let rest = groups.len().saturating_sub(MAX_GROUPS);
    groups.truncate(MAX_GROUPS);
    json!({
        "totalMatched": result["totalMatched"],
        "counted": elements.len(),
        "groups": groups.into_iter().map(|(k, n, ids)| json!({"category|family|type|level": k, "count": n, "sample_ids": ids})).collect::<Vec<_>>(),
        "groups_omitted": rest,
        "next": "这是汇总。要明细：加过滤条件缩小范围，或传 detail=full / limit / include_parameters；单个构件用 revit_get_element_details。",
    })
}

fn image_block(path: &std::path::Path) -> Option<Value> {
    let bytes = std::fs::read(path).ok().filter(|b| b.len() <= 1_500_000)?;
    Some(json!({"type": "image", "mimeType": "image/png", "data": base64(&bytes)}))
}

fn base64(data: &[u8]) -> String {
    const T: &[u8] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut out = String::with_capacity(data.len().div_ceil(3) * 4);
    for c in data.chunks(3) {
        let n = (c[0] as u32) << 16 | (*c.get(1).unwrap_or(&0) as u32) << 8 | *c.get(2).unwrap_or(&0) as u32;
        for i in 0..4 {
            if i <= c.len() {
                out.push(T[(n >> (18 - 6 * i)) as usize & 63] as char);
            } else {
                out.push('=');
            }
        }
    }
    out
}

fn tool_list() -> Vec<Value> {
    let prop = |t: &str, d: &str| json!({"type": t, "description": d});
    let tool = |name: &str, desc: &str, props: Value, required: Value| {
        json!({"name": name, "description": desc, "inputSchema": {"type": "object", "properties": props, "required": required}})
    };
    let mut list = vec![
        tool("revit_status", "先调这个：看有哪些 Revit 开着 AI 端口、主线程是否空闲、往返耗时、有没有弹窗挡着。", json!({}), json!([])),
        tool(
            "revit_run_python",
            "在 Revit 主线程执行 IronPython 3.4 代码（需全权限）。预置 doc, uidoc, uiapp, app, DB, UI, params；返回值赋给 result。改模型要自己开 DB.Transaction。\
             整段脚本默认合成一步撤销，出错整体回滚；返回 changes（增删改的构件 ID）、transactions、revitWarnings、出错行号、print 输出。\
             脚本里弹出的对话框默认按取消处理。超过 wait_seconds 没跑完会返回 job_id。切换视图/打开文档/保存/同步要传 single_undo=false。",
            json!({
                "code": prop("string", "Python 代码"),
                "code_file": prop("string", "或：用户电脑上的 .py 文件完整路径"),
                "args": prop("object", "脚本里用 params 读到"),
                "dry_run": prop("boolean", "试运行：执行后整体回滚，只看会改什么（脚本写磁盘文件等不会回滚）；默认附当前视图改前、改后两张图"),
                "preview": prop("boolean", "试运行要不要出图，默认 true"),
                "preview_view_id": prop("integer", "出图用哪个视图，默认当前视图"),
                "single_undo": prop("boolean", "默认 true"),
                "undo_name": prop("string", "撤销列表里显示的名字"),
                "dialogs": {"type": "string", "enum": ["cancel", "show"], "description": "默认 cancel；要测插件自己的对话框用 show"},
                "wait_seconds": prop("integer", "这次调用最多等几秒，默认 40，最大 55"),
                "timeout_seconds": prop("integer", "排队加执行的总上限，默认 600，最大 3600")
            }),
            json!([]),
        ),
        tool("revit_job_result", "继续等一个没跑完的任务并取结果。", json!({"job_id": prop("string", ""), "wait_seconds": prop("integer", "默认 40")}), json!(["job_id"])),
        tool("revit_job_cancel", "取消还在排队、没开始执行的脚本任务。", json!({"job_id": prop("string", "")}), json!(["job_id"])),
        tool("revit_undo", "让 Revit 撤销最后一步（和 Ctrl+Z 一样，撤的可能是用户自己刚做的操作，先确认）。", json!({}), json!([])),
        tool("revit_dialogs", "列出 Revit 当前的弹窗（标题、文字、按钮）。Revit 被弹窗卡住时也能用。", json!({}), json!([])),
        tool("revit_dialog_click", "点弹窗上的按钮。确认类、覆盖、删除、同步这类按钮要先问用户。", json!({"window": prop("integer", "revit_dialogs 给的 window"), "button": prop("string", "按钮文字")}), json!(["window", "button"])),
        tool("revit_read_output", "读取被截断的长结果的后续部分。", json!({"output_id": prop("string", ""), "offset": prop("integer", "")}), json!(["output_id"])),
        tool("revit_list_instances", "列出开着 AI 端口的 Revit。", json!({}), json!([])),
        tool("revit_select_instance", "开着多个 Revit 时选一个。", json!({"port": prop("integer", ""), "revit_year": prop("string", ""), "doc_contains": prop("string", "")}), json!([])),
    ];
    let table: Vec<Value> = serde_json::from_str(HOST_TOOLS).expect("host_tools.json");
    list.extend(table.iter().map(|t| {
        let mut tool = json!({"name": t["name"], "description": t["description"], "inputSchema": t["inputSchema"]});
        if t["name"] == "revit_query_elements" {
            tool["description"] = json!(format!("{} 超过 {SUMMARY_OVER} 个时默认只给按类型分组的数量和样例 ID。", t["description"].as_str().unwrap_or("")));
            tool["inputSchema"]["properties"]["detail"] = json!({"type": "string", "enum": ["summary", "full"]});
        }
        tool
    }));
    list
}

const INSTRUCTIONS: &str = "天河落 AI 端口（Revit 2018-2026）。长度、坐标、标高单位 mm（revit_run_python 里直接用 Revit API 时是英尺）。\
先调 revit_status。不要在脚本里弹对话框。返回里有 revitWarnings 要原样转告用户。任务没跑完时不要重发，用 revit_job_result。";

fn handle(state: &State, msg: &Value) -> Option<Value> {
    let id = msg.get("id")?.clone(); // 通知不回复
    let result = match msg["method"].as_str().unwrap_or("") {
        "initialize" => json!({
            "protocolVersion": msg["params"]["protocolVersion"].as_str().unwrap_or("2025-06-18"),
            "capabilities": {"tools": {}},
            "serverInfo": {"name": "thl-revit", "version": env!("CARGO_PKG_VERSION")},
            "instructions": INSTRUCTIONS,
        }),
        "ping" => json!({}),
        "tools/list" => json!({"tools": tool_list()}),
        "tools/call" => {
            let name = msg["params"]["name"].as_str().unwrap_or("");
            let args = msg["params"]["arguments"].as_object().cloned().unwrap_or_default();
            let mut r = state.call(name, &args);
            state.append_finished(&mut r);
            json!({"content": r.content, "isError": r.is_error})
        }
        m => return Some(json!({"jsonrpc": "2.0", "id": id, "error": {"code": -32601, "message": format!("unknown method {m}")}})),
    };
    Some(json!({"jsonrpc": "2.0", "id": id, "result": result}))
}

fn main() {
    sweep_old();
    let state = Arc::new(State::default());
    let out = Arc::new(Mutex::new(std::io::stdout()));
    let mut workers = Vec::new();
    for line in std::io::stdin().lock().lines() {
        let Ok(line) = line else { break };
        let Ok(msg) = serde_json::from_str::<Value>(&line) else { continue };
        let (state, out) = (state.clone(), out.clone());
        // 每条请求一个线程：长任务进行时仍能查状态、处理弹窗
        workers.push(std::thread::spawn(move || {
            if let Some(reply) = handle(&state, &msg) {
                let mut o = out.lock().unwrap();
                let _ = writeln!(o, "{reply}");
                let _ = o.flush();
            }
        }));
        workers.retain(|w| !w.is_finished());
    }
    for w in workers {
        let _ = w.join();
    }
}
