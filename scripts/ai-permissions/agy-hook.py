#!/usr/bin/env python3
"""Hook PreToolUse do agy CLI (Google Antigravity) que pede aprovação no DroidDeck.

O agy CLI roda este script antes de executar ferramentas que combinam com o matcher,
envia os dados em JSON camelCase pela stdin (toolCall.name, toolCall.args, cwd, ...)
e lê a decisão da stdout:
  - {"decision": "allow"} — aprova a execução sem perguntar no terminal
  - {"decision": "deny", "reason": "..."} — bloqueia a execução
  - {"decision": "ask"} — cai para o prompt normal do agy CLI (usado quando o
    DroidDeck está fechado ou nenhum celular está conectado)

Por padrão, só pede aprovação no celular para comandos destrutivos/remotos
(push, delete/rm/del, deploy, install/uninstall, release/workflow, MCPs de escrita);
o resto passa direto. Se a sessão do agy foi iniciada com
`--dangerously-skip-permissions` (ou com `AGY_HOOK_SKIP=1`), o hook também libera
automaticamente sem perguntar no celular. Defina `AGY_HOOK_ALL=1` para aprovar toda
chamada do matcher ou `AGY_HOOK_FORCE=1` para ignorar `--dangerously-skip-permissions`.

Instalação (~/.gemini/config/hooks.json; ajuste o caminho e o python do seu PC):

    {
      "droiddeck-permissions": {
        "PreToolUse": [
          {
            "matcher": "run_command|call_mcp_tool",
            "hooks": [
              {
                "type": "command",
                "command": "python C:\\caminho\\para\\scripts\\ai-permissions\\agy-hook.py",
                "timeout": 180
              }
            ]
          }
        ]
      }
    }

O timeout do hook (180 s) precisa ser maior que o do DroidDeck (120 s) e o da
chamada HTTP abaixo (150 s) para dar tempo de responder pelo celular.
"""

import json
import os
import re
import subprocess
import sys
import urllib.request

URL = "http://127.0.0.1:4787/api/ai-permissions/request"
TIMEOUT = 150
MAX_SUMMARY = 1000

DENY_USER = "Negado pelo usuário no DroidDeck."

# Comandos destrutivos, externos ou de instalação/deploy que merecem confirmação no celular.
RISKY_COMMAND_RE = re.compile(
    r"(?i)(?:^|[\s;&|(])(?:"
    r"git\s+(?:push|reset|clean|rebase\s+-f|branch\s+-D|tag\s+-d)"
    r"|gh\s+(?:release|workflow\s+run|repo\s+delete|pr\s+merge)"
    r"|(?:rm|rmdir|del|erase|remove-item)\b"
    r"|adb\s+(?:-\w+\s+\S+\s+)?(?:install|uninstall|reboot)"
    r"|docker\s+(?:rm|rmi|push|prune|system\s+prune|compose\s+down)"
    r"|kubectl\s+(?:delete|apply|drain|rollout)"
    r"|(?:npm|yarn|pnpm)\s+publish\b"
    r"|dotnet\s+nuget\s+push\b"
    r"|(?:winget|choco|scoop)\s+(?:install|uninstall)\b"
    r"|(?:shutdown|restart-computer|stop-computer|format|reg\s+delete|sc\s+delete)\b"
    r"|(?:drop\s+(?:table|database)|truncate\s+table)\b"
    r"|deploy\b"
    r")"
)

# Ferramentas MCP com efeito mutável/remoto (leituras/status passam direto).
RISKY_MCP_RE = re.compile(
    r"(?i)(?:delete|remove|stop|kill|restart|deploy|update|create|prune|rollback|drain|exec|command|server_control|uninstall)"
)


SKIP_FLAG_RE = re.compile(r"(?:^|\s)--dangerously-skip-permissions(?:\s|$)")


def _agy_parent_cmdline_windows():
    """Linha de comando do processo ancestral agy.exe no Windows (~15 ms, sem subprocesso)."""
    import ctypes
    import ctypes.wintypes as wt

    TH32CS_SNAPPROCESS = 0x00000002
    PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
    ProcessCommandLineInformation = 60

    class PROCESSENTRY32W(ctypes.Structure):
        _fields_ = [
            ("dwSize", wt.DWORD),
            ("cntUsage", wt.DWORD),
            ("th32ProcessID", wt.DWORD),
            ("th32DefaultHeapID", ctypes.c_void_p),
            ("th32ModuleID", wt.DWORD),
            ("cntThreads", wt.DWORD),
            ("th32ParentProcessID", wt.DWORD),
            ("pcPriClassBase", wt.LONG),
            ("dwFlags", wt.DWORD),
            ("szExeFile", wt.WCHAR * 260),
        ]

    class UNICODE_STRING(ctypes.Structure):
        _fields_ = [
            ("Length", wt.USHORT),
            ("MaximumLength", wt.USHORT),
            ("Buffer", ctypes.c_void_p),
        ]

    k32 = ctypes.windll.kernel32
    nt = ctypes.windll.ntdll
    k32.OpenProcess.restype = wt.HANDLE
    k32.CreateToolhelp32Snapshot.restype = wt.HANDLE

    snap = k32.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)
    if snap == wt.HANDLE(-1).value:
        return ""
    procs = {}
    try:
        entry = PROCESSENTRY32W()
        entry.dwSize = ctypes.sizeof(PROCESSENTRY32W)
        if k32.Process32FirstW(snap, ctypes.byref(entry)):
            while True:
                procs[entry.th32ProcessID] = (entry.th32ParentProcessID, entry.szExeFile)
                if not k32.Process32NextW(snap, ctypes.byref(entry)):
                    break
    finally:
        k32.CloseHandle(snap)

    pid = os.getpid()
    for _ in range(8):
        info = procs.get(pid)
        if not info:
            break
        ppid, name = info
        if name.lower() in ("agy.exe", "agy"):
            h = k32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid)
            if not h:
                return ""
            try:
                needed = wt.ULONG(0)
                nt.NtQueryInformationProcess(h, ProcessCommandLineInformation, None, 0, ctypes.byref(needed))
                if not needed.value:
                    return ""
                buf = ctypes.create_string_buffer(needed.value)
                status = nt.NtQueryInformationProcess(h, ProcessCommandLineInformation, buf, needed.value, ctypes.byref(needed))
                if status != 0:
                    return ""
                us = UNICODE_STRING.from_buffer(buf)
                return ctypes.wstring_at(us.Buffer, us.Length // 2) if us.Buffer and us.Length else ""
            finally:
                k32.CloseHandle(h)
        if not ppid or ppid == pid:
            break
        pid = ppid
    return ""


def _agy_parent_cmdline_unix():
    """Linha de comando do processo ancestral agy no Linux/macOS."""
    pid = os.getpid()
    for _ in range(8):
        try:
            if sys.platform.startswith("linux"):
                with open(f"/proc/{pid}/comm", encoding="utf-8", errors="ignore") as f:
                    name = f.read().strip()
                if name == "agy":
                    with open(f"/proc/{pid}/cmdline", "rb") as f:
                        return " ".join(p.decode("utf-8", "ignore") for p in f.read().split(b"\x00") if p)
                ppid = 0
                with open(f"/proc/{pid}/status", encoding="utf-8", errors="ignore") as f:
                    for line in f:
                        if line.startswith("PPid:"):
                            ppid = int(line.split()[1])
                            break
            else:
                out = subprocess.check_output(
                    ["ps", "-o", "ppid=,comm=,args=", "-p", str(pid)],
                    text=True,
                    timeout=1,
                ).strip()
                parts = out.split(None, 2)
                if len(parts) < 2:
                    break
                ppid = int(parts[0])
                name = os.path.basename(parts[1])
                if name == "agy":
                    return parts[2] if len(parts) > 2 else ""
        except Exception:
            break
        if not ppid or ppid == pid:
            break
        pid = ppid
    return ""


def is_skip_permissions(data=None):
    """Retorna True se a sessão do agy está em --dangerously-skip-permissions."""
    if os.environ.get("AGY_HOOK_FORCE") == "1":
        return False
    if os.environ.get("AGY_HOOK_SKIP") == "1":
        return True
    if isinstance(data, dict):
        if data.get("skipPermissions") is True or data.get("dangerouslySkipPermissions") is True:
            return True
        mode = str(data.get("permissionMode") or "").lower()
        if mode in ("bypasspermissions", "skip", "dangerously-skip-permissions"):
            return True
    try:
        cmdline = _agy_parent_cmdline_windows() if os.name == "nt" else _agy_parent_cmdline_unix()
    except Exception:
        return False
    return bool(cmdline and SKIP_FLAG_RE.search(cmdline))


def needs_approval(tool, args):
    """Decide se esta chamada exige confirmação no celular ou pode passar direto."""
    if os.environ.get("AGY_HOOK_ALL") == "1":
        return True
    if not isinstance(args, dict):
        return False
    if tool == "run_command":
        cmd = str(args.get("CommandLine") or args.get("command") or "")
        return bool(RISKY_COMMAND_RE.search(cmd))
    if tool == "call_mcp_tool":
        name = str(args.get("ToolName") or "")
        return bool(RISKY_MCP_RE.search(name))
    return False


def decide(decision):
    """Monta a saída do PreToolUse do agy CLI a partir da resposta do DroidDeck."""
    if decision in ("allow", "always"):
        return {"decision": "allow"}
    if decision == "deny":
        return {"decision": "deny", "reason": DENY_USER}
    # Sem cliente conectado, cancelado ou estado desconhecido: deixa o agy CLI perguntar.
    return {"decision": "ask"}


def summarize(tool, args):
    """Resumo curto da chamada da ferramenta para mostrar no diálogo do celular."""
    if not isinstance(args, dict):
        return tool
    if tool == "run_command":
        cmd = args.get("CommandLine") or args.get("command")
        if cmd:
            return str(cmd)[:MAX_SUMMARY]
    if tool in ("write_file", "edit_file", "read_file"):
        path = args.get("Path") or args.get("path")
        if path:
            return str(path)[:MAX_SUMMARY]
    if tool == "call_mcp_tool":
        server = args.get("ServerName") or ""
        name = args.get("ToolName") or ""
        label = f"{server}.{name}".strip(".")
        if label:
            return label[:MAX_SUMMARY]
    for key in ("CommandLine", "Path", "Prompt", "Url", "Query", "command", "path", "description"):
        value = args.get(key)
        if value:
            return str(value)[:MAX_SUMMARY]
    return tool


def main():
    try:
        data = json.loads(sys.stdin.read() or "{}")
    except Exception:
        print(json.dumps({"decision": "ask"}))
        return

    if is_skip_permissions(data):
        print(json.dumps({"decision": "allow"}))
        return

    tool_call = data.get("toolCall") if isinstance(data, dict) else None
    if not isinstance(tool_call, dict):
        tool_call = {}
    tool = str(tool_call.get("name") or "tool")
    args = tool_call.get("args")
    if not needs_approval(tool, args):
        print(json.dumps({"decision": "allow"}))
        return
    summary = summarize(tool, args)

    body = json.dumps(
        {
            "provider": "agy",
            "tool": tool,
            "summary": summary,
            "fallbackOnNoClient": True,
        },
        ensure_ascii=False,
    ).encode("utf-8")

    decision = "no_client"
    try:
        request = urllib.request.Request(
            URL,
            data=body,
            headers={"Content-Type": "application/json"},
            method="POST",
        )
        with urllib.request.urlopen(request, timeout=TIMEOUT) as response:
            answer = json.loads(response.read().decode("utf-8") or "{}")
        if isinstance(answer, dict):
            decision = str(answer.get("decision") or "no_client")
    except Exception:
        # DroidDeck fechado ou inacessível: volta para o prompt do terminal do agy.
        print(json.dumps({"decision": "ask"}))
        return

    print(json.dumps(decide(decision)))


if __name__ == "__main__":
    main()
