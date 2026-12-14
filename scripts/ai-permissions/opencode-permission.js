// Plugin do OpenCode (API v1) que pede aprovação no DroidDeck.
//
// Como intercepta: o hook `permission.ask` existe nos tipos do SDK, mas o sistema de
// permissão do OpenCode nunca o chama — ele publica o evento `permission.asked` no
// barramento (ver anomalyco/opencode #7006/#9229). O caminho que funciona é escutar
// esse evento no hook genérico `event` e responder com client.permission.reply:
// "once" (allow), "always" ou "reject" (deny). Enquanto não responde, o OpenCode
// segura a ferramenta, então esperar a decisão do celular bloqueia a execução de
// verdade. Nas builds novas o evento pode vir como `permission.v2.asked`, com
// action/resources no lugar de permission/patterns, e o reply pode pedir `decision`
// no lugar de `reply` — este arquivo tenta os dois formatos, nessa ordem.
//
// Instalação: copie para ~/.config/opencode/plugins/droiddeck-permissions.js
// (Windows: %USERPROFILE%\.config\opencode\plugins\droiddeck-permissions.js) ou para
// .opencode/plugins/ na raiz do projeto, e reinicie o OpenCode. Sem o DroidDeck
// rodando, toda permissão é rejeitada (fail closed). No modo headless (`opencode run`) o
// núcleo auto-rejeita sem esperar este plugin — a aprovação vale na TUI interativa e no
// servidor, onde o núcleo aguarda esta resposta.

const URL = "http://127.0.0.1:4787/api/ai-permissions/request";
const TIMEOUT_MS = 150000;
const MAX_SUMMARY = 1000;

// Um pedido pode aparecer em mais de um formato de evento; responde uma vez só.
const seen = new Set();

async function askDroidDeck(tool, summary) {
  const signal =
    typeof AbortSignal !== "undefined" && AbortSignal.timeout
      ? AbortSignal.timeout(TIMEOUT_MS)
      : undefined;
  const response = await fetch(URL, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ provider: "opencode", tool, summary }),
    signal,
  });
  const data = await response.json().catch(() => ({}));
  const decision = data && data.decision;
  if (decision === "allow") return "once";
  if (decision === "always") return "always";
  return "reject";
}

async function replyPermission(client, props, directory, reply) {
  const requestID = props.id ?? props.requestID;
  const sessionID = props.sessionID ?? props.sessionId ?? undefined;
  if (!client || !requestID) return false;

  const attempts = [];
  // REST direto no servidor que hospeda este plugin primeiro: é o formato do OpenAPI 1.19.x
  // (POST /permission/{requestID}/reply com {reply}; campo extra no corpo é recusado) e o
  // client do SDK nesta versão não aceita as assinaturas tentadas antes — a REST respondeu.
  // A URL do servidor mora no getConfig() do client do SDK (baseUrl direto vem undefined).
  let discovered = "";
  try { discovered = client._client?.getConfig?.()?.baseUrl || ""; } catch {}
  const base = (discovered || client.baseUrl || client._baseUrl || "http://127.0.0.1:4096").replace(/\/$/, "");
  attempts.push(async () => {
    const r = await fetch(`${base}/permission/${requestID}/reply`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ reply }),
    });
    if (!r.ok) throw new Error(`HTTP ${r.status}`);
  });
  if (client.permission?.reply) {
    attempts.push(() => client.permission.reply({ requestID, reply }));
    attempts.push(() =>
      client.permission.reply({ requestID, reply, directory: directory || undefined }),
    );
  }
  if (client.v2?.session?.permission?.reply) {
    attempts.push(() => client.v2.session.permission.reply({ sessionID, requestID, reply }));
  }
  if (sessionID) {
    attempts.push(async () => {
      const r = await fetch(`${base}/session/${sessionID}/permissions/${requestID}`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ response: reply }),
      });
      if (!r.ok) throw new Error(`HTTP ${r.status}`);
    });
  }

  for (const attempt of attempts) {
    try {
      await attempt();
      return true;
    } catch {
      // Outro formato de reply: tenta o próximo.
    }
  }
  return false;
}

function describe(props, tool) {
  const patterns = props.patterns ?? props.resources;
  const candidates = [
    props.title,
    props.metadata?.title,
    Array.isArray(patterns) && patterns.length > 0 ? patterns.join(", ") : "",
    props.description,
    tool,
  ];
  for (const candidate of candidates) {
    if (typeof candidate === "string" && candidate.trim().length > 0) {
      return candidate.trim().slice(0, MAX_SUMMARY);
    }
  }
  return tool;
}

export const DroidDeckPermissions = async ({ client, directory }) => {
  return {
    event: async ({ event }) => {
      if (!event || (event.type !== "permission.asked" && event.type !== "permission.v2.asked")) {
        return;
      }
      // v1: event.properties; builds novas: event.data (action/resources).
      const props = event.properties ?? event.data ?? {};
      const requestID = props.id ?? props.requestID;
      if (!requestID || seen.has(requestID)) return;
      seen.add(requestID);

      const tool =
        (typeof props.permission === "string" && props.permission) ||
        (typeof props.action === "string" && props.action) ||
        "tool";
      const summary = describe(props, tool);

      let reply = "reject";
      try {
        reply = await askDroidDeck(tool, summary);
      } catch {
        reply = "reject"; // DroidDeck fora do ar ou sem resposta: nega.
      }
      await replyPermission(client, props, directory, reply);
      seen.delete(requestID);
    },
  };
};

export default DroidDeckPermissions;
