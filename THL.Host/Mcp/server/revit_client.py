# -*- coding: utf-8 -*-
"""Multi-instance Revit TCP JSON-RPC client for THL.Mcp.Addin (Revit 2018-2026)."""
import json
import os
import socket
import threading
from typing import Any, Dict, List, Optional


class RevitBridgeClient:
    """自动发现并连接本机运行的天河落 Revit MCP 宿主（支持多开 Revit 切换）。"""

    def __init__(self) -> None:
        self._lock = threading.Lock()
        self._req_id = 0
        self._selected_port: Optional[int] = None
        self._selected_pid: Optional[int] = None

    @staticmethod
    def registry_path() -> str:
        appdata = os.environ.get("APPDATA", "")
        return os.path.join(appdata, "Tianheluo", "mcp-instances.json")

    def _read_registry(self) -> Dict[str, Any]:
        try:
            with open(self.registry_path(), "r", encoding="utf-8-sig") as f:
                data = json.load(f)
            return data if isinstance(data, dict) else {}
        except Exception:
            return {}

    def _token_for(self, port: int) -> str:
        """天河落 AI 端口每次启动随机生成令牌，只写在当前用户的 mcp-instances.json 里；每条请求都要带上。"""
        for info in self._read_registry().values():
            if isinstance(info, dict) and int(info.get("port") or 0) == int(port):
                return str(info.get("token") or "")
        return ""

    def _raw_call(self, port: int, method: str, params: Optional[Dict[str, Any]] = None, timeout: float = 120.0) -> Dict[str, Any]:
        with self._lock:
            self._req_id += 1
            rid = self._req_id

        payload = json.dumps(
            {"id": rid, "method": method, "params": params or {}, "token": self._token_for(port)},
            ensure_ascii=False,
        ) + "\n"

        with socket.create_connection(("127.0.0.1", int(port)), timeout=timeout) as sock:
            sock.settimeout(timeout)
            sock.sendall(payload.encode("utf-8"))
            chunks = []
            while True:
                buf = sock.recv(65536)
                if not buf:
                    break
                chunks.append(buf)
                if b"\n" in buf:
                    break
            raw = b"".join(chunks).decode("utf-8", errors="replace").strip()
            if not raw:
                raise RuntimeError("Revit MCP 桥接服务返回空响应。")
            first_line = raw.splitlines()[0]
            return json.loads(first_line)

    def discover_instances(self) -> List[Dict[str, Any]]:
        """扫描注册表并探测所有存活的 Revit 实例。"""
        reg_file = self.registry_path()
        candidates: List[Dict[str, Any]] = []
        if os.path.exists(reg_file):
            try:
                with open(reg_file, "r", encoding="utf-8-sig") as f:
                    data = json.load(f)
                if isinstance(data, dict):
                    for _, info in data.items():
                        if isinstance(info, dict) and info.get("port"):
                            candidates.append(info)
            except Exception:
                pass

        alive: List[Dict[str, Any]] = []
        seen_ports = set()
        for info in candidates:
            port = int(info["port"])
            if port in seen_ports:
                continue
            seen_ports.add(port)
            try:
                resp = self._raw_call(port, "ping", {}, timeout=1.5)
                if resp.get("ok"):
                    r = resp["result"]
                    r["selected"] = (self._selected_port == port)
                    alive.append(r)
            except Exception:
                continue

        alive.sort(key=lambda x: (x.get("revitYear", ""), x.get("port", 0)), reverse=True)
        return alive

    def select_instance(self, port: Optional[int] = None, revit_year: Optional[str] = None, doc_contains: Optional[str] = None) -> Dict[str, Any]:
        alive = self.discover_instances()
        if not alive:
            raise RuntimeError("未检测到正在运行的 Revit（请确认已启动 Revit，并在「天河落 → AI 端口」里点了「启动 AI 端口」）。")

        chosen = None
        for inst in alive:
            if port is not None and int(inst["port"]) == int(port):
                chosen = inst
                break
            if revit_year and str(inst.get("revitYear")) == str(revit_year):
                if not doc_contains or doc_contains.lower() in (inst.get("docTitle") or "").lower():
                    chosen = inst
                    break
            if doc_contains and doc_contains.lower() in (inst.get("docTitle") or "").lower():
                chosen = inst
                break

        if chosen is None:
            raise RuntimeError(f"未找到匹配的 Revit 实例。当前存活实例：{json.dumps(alive, ensure_ascii=False)}")

        self._selected_port = int(chosen["port"])
        self._selected_pid = int(chosen["pid"])
        chosen["selected"] = True
        return chosen

    def _resolve_port(self) -> int:
        if self._selected_port is not None:
            try:
                resp = self._raw_call(self._selected_port, "ping", {}, timeout=1.5)
                if resp.get("ok"):
                    return self._selected_port
            except Exception:
                self._selected_port = None

        alive = self.discover_instances()
        if not alive:
            raise RuntimeError(
                "未连接到任何 Revit 实例。请打开 Revit（2018-2026），确认「天河落 → AI 端口」处于运行状态。"
            )
        self._selected_port = int(alive[0]["port"])
        self._selected_pid = int(alive[0]["pid"])
        return self._selected_port

    def call(self, method: str, params: Optional[Dict[str, Any]] = None, timeout: float = 120.0) -> Any:
        port = self._resolve_port()
        # 可选参数为 None 时不发送（等同于没传），避免 Revit 端把 JSON null 当成数值解析出错
        params = {k: v for k, v in (params or {}).items() if v is not None}
        resp = self._raw_call(port, method, params, timeout=timeout)
        if not resp.get("ok"):
            err = resp.get("error") or {}
            raise RuntimeError(f"Revit 执行失败 [{err.get('code', -1)}]: {err.get('message', 'Unknown error')}")
        result = resp.get("result")
        warnings = resp.get("revitWarnings")
        if warnings:
            # 写入时被静默处理的 Revit 警告：带回给 AI，不能悄悄吞掉
            if isinstance(result, dict):
                result = dict(result)
                result["revitWarnings"] = warnings
            else:
                result = {"result": result, "revitWarnings": warnings}
        return result
