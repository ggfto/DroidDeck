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
o resto passa direto. Defina AGY_HOOK_ALL=1 para aprovar toda chamada do matcher.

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
