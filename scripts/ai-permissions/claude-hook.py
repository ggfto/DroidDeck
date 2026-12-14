#!/usr/bin/env python3
"""Hook PermissionRequest do Claude Code que pede aprovação no DroidDeck.

O Claude Code roda este script quando uma ferramenta precisa de permissão, manda o
pedido em JSON pela stdin (tool_name, tool_input, session_id, permission_suggestions)
e lê a decisão da stdout: um único objeto JSON com
hookSpecificOutput.decision.behavior = "allow" ou "deny" (com message no deny).
Exit code 2 NÃO decide nada neste evento — só o JSON decide. Enquanto este script
espera, a ferramenta fica parada; sem resposta no prazo, nega.

Instalação (~/.claude/settings.json; ajuste o caminho e o python do seu PC):

    {
      "hooks": {
        "PermissionRequest": [
          {
            "hooks": [
              {
                "type": "command",
                "command": "python3 /caminho/para/scripts/ai-permissions/claude-hook.py",
                "timeout": 180
              }
            ]
          }
        ]
      }
    }

Sem "matcher", todo pedido de permissão passa pelo celular — é o ponto. O timeout
do hook (180) precisa ser maior que o do DroidDeck (120) e o da chamada abaixo (150)
para sobrar tempo de imprimir a decisão. No Windows o comando costuma ser
"py C:\\caminho\\claude-hook.py" (ou o python.exe do Claude Code).

Nota Codex (fora deste arquivo): o Codex tem um PermissionRequest documentado com a
mesma saída; para usá-lo, registre um hook equivalente em ~/.codex/hooks.json
(precisa aprovar em /hooks), troque o provider abaixo para "codex" e não devolva
updatedInput/updatedPermissions — lá eles malformam a decisão.
"""

import json
import sys
import urllib.request

URL = "http://127.0.0.1:4787/api/ai-permissions/request"
TIMEOUT = 150
MAX_SUMMARY = 1000

DENY_FALLBACK = "Não consegui confirmar a aprovação no DroidDeck; negado por precaução."
DENY_USER = "Negado pelo usuário no DroidDeck."
DENY_ALWAYS = (
    'O usuário escolheu "sempre permitir", mas este hook não tem como salvar '
    "essa regra: negado. Aprove uma vez ou ajuste as permissões do Claude Code."
)


def decide(decision):
    """Monta a saída do PermissionRequest a partir da palavra do DroidDeck."""
    specific = {"hookEventName": "PermissionRequest"}
    if decision == "allow":
        specific["decision"] = {"behavior": "allow"}
    elif decision == "always":
        specific["decision"] = {"behavior": "deny", "message": DENY_ALWAYS}
    else:
        specific["decision"] = {"behavior": "deny", "message": DENY_USER}
    return {"hookSpecificOutput": specific}


def deny(message):
    return {
        "hookSpecificOutput": {
            "hookEventName": "PermissionRequest",
            "decision": {"behavior": "deny", "message": message},
        }
    }


def summarize(tool, tool_input):
    """Resumo curto do que vai rodar, para caber na tela que aprova."""
    if not isinstance(tool_input, dict):
        return tool
    if tool == "Bash":
        value = tool_input.get("command")
        if value:
            return str(value)[:MAX_SUMMARY]
    if tool in ("Write", "Edit", "MultiEdit", "NotebookEdit"):
        value = tool_input.get("file_path")
        if value:
            return str(value)[:MAX_SUMMARY]
    for key in ("description", "command", "file_path", "path", "pattern", "url"):
        value = tool_input.get(key)
        if value:
            return str(value)[:MAX_SUMMARY]
    return tool


def main():
    try:
        data = json.loads(sys.stdin.read() or "{}")
    except Exception:
        # ensure_ascii de propósito: a saída é JSON escapado (\uXXXX), sem depender
        # da codificação do console do Windows para os acentos da mensagem.
        print(json.dumps(deny(DENY_FALLBACK)))
        return

    tool = str(data.get("tool_name") or "tool")
    summary = summarize(tool, data.get("tool_input"))
    body = json.dumps(
        {"provider": "claude", "tool": tool, "summary": summary}, ensure_ascii=False
    ).encode("utf-8")

    decision = "deny"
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
            decision = str(answer.get("decision") or "deny")
    except Exception:
        # DroidDeck fechado, sem resposta no prazo, rede...: na dúvida, nega.
        print(json.dumps(deny(DENY_FALLBACK)))
        return

    print(json.dumps(decide(decision)))


if __name__ == "__main__":
    main()
