import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';

final _placeholderRe = RegExp(r'\$\(([A-Za-z0-9_.-]+)\)');

/// Lê o valor atual (como string ou nulo) de uma fonte de estado/variável
/// (ex.: `obs.recording`, `teams.muted`, `slack.dnd`, `var.placar`, `cpu`, `time`).
String? readLiveValue(
  String key, {
  Map<String, dynamic> customVars = const {},
  Map<String, dynamic> obs = const {},
  Map<String, dynamic> discord = const {},
  Map<String, dynamic> spotify = const {},
  Map<String, dynamic> teams = const {},
  Map<String, dynamic> streamlabs = const {},
  Map<String, dynamic> slack = const {},
  Map<String, dynamic> windows = const {},
  SystemStats? stats,
  DateTime? now,
}) {
  final rawKey = key.trim();
  if (rawKey.isEmpty) return null;

  // Variáveis customizadas (aceita "nome" ou "var.nome", case-insensitive).
  final customKey = rawKey.toLowerCase().startsWith('var.') ? rawKey.substring(4) : rawKey;
  for (final e in customVars.entries) {
    if (e.key.toLowerCase() == customKey.toLowerCase()) {
      return e.value?.toString() ?? '';
    }
  }

  final lower = rawKey.toLowerCase();
  final dt = now ?? DateTime.now();
  String two(int n) => n.toString().padLeft(2, '0');
  switch (lower) {
    case 'time':
      return '${two(dt.hour)}:${two(dt.minute)}';
    case 'time.seconds':
      return '${two(dt.hour)}:${two(dt.minute)}:${two(dt.second)}';
    case 'date':
      return '${dt.year}-${two(dt.month)}-${two(dt.day)}';
    case 'cpu':
      return stats == null ? null : '${stats.cpuUsage.round()}%';
    case 'ram':
      return stats == null ? null : '${stats.ramUsedPercent.round()}%';
    case 'gpu':
      return stats == null ? null : '${stats.gpuUsage.round()}%';
  }

  String? lookup(Map<String, dynamic> map, String field) {
    final candidates = field == 'scene' ? ['currentScene', 'scene'] : [field];
    for (final c in candidates) {
      for (final e in map.entries) {
        if (e.key.toLowerCase() == c.toLowerCase()) {
          final v = e.value;
          if (v == null) return '';
          if (v is bool) return v ? 'true' : 'false';
          return v.toString();
        }
      }
    }
    return null;
  }

  if (lower.startsWith('obs.')) return lookup(obs, lower.substring(4));
  if (lower.startsWith('discord.')) return lookup(discord, lower.substring(8));
  if (lower.startsWith('spotify.')) return lookup(spotify, lower.substring(8));
  if (lower.startsWith('teams.')) return lookup(teams, lower.substring(6));
  if (lower.startsWith('streamlabs.')) return lookup(streamlabs, lower.substring(11));
  if (lower.startsWith('slack.')) return lookup(slack, lower.substring(6));
  if (lower.startsWith('windows.')) return lookup(windows, lower.substring(8));

  return null;
}

/// Interpola `$(...)` num texto usando os snapshots passados. Chaves desconhecidas ficam intactas.
String resolveVariablesFromSources(
  String text, {
  Map<String, dynamic> customVars = const {},
  Map<String, dynamic> obs = const {},
  Map<String, dynamic> discord = const {},
  Map<String, dynamic> spotify = const {},
  Map<String, dynamic> teams = const {},
  Map<String, dynamic> streamlabs = const {},
  Map<String, dynamic> slack = const {},
  Map<String, dynamic> windows = const {},
  SystemStats? stats,
  DateTime? now,
}) {
  if (!text.contains(r'$(')) return text;
  return text.replaceAllMapped(_placeholderRe, (m) {
    final val = readLiveValue(
      m.group(1)!,
      customVars: customVars,
      obs: obs,
      discord: discord,
      spotify: spotify,
      teams: teams,
      streamlabs: streamlabs,
      slack: slack,
      windows: windows,
      stats: stats,
      now: now,
    );
    return val ?? m.group(0)!;
  });
}

/// Avalia uma lista de feedbacks visuais e retorna o primeiro que casar com o estado ao vivo.
ButtonFeedback? evaluateFeedbacksFromSources(
  List<ButtonFeedback> feedbacks, {
  Map<String, dynamic> customVars = const {},
  Map<String, dynamic> obs = const {},
  Map<String, dynamic> discord = const {},
  Map<String, dynamic> spotify = const {},
  Map<String, dynamic> teams = const {},
  Map<String, dynamic> streamlabs = const {},
  Map<String, dynamic> slack = const {},
  Map<String, dynamic> windows = const {},
  SystemStats? stats,
}) {
  for (final fb in feedbacks) {
    if (fb.source.trim().isEmpty) continue;
    final actual = readLiveValue(
      fb.source,
      customVars: customVars,
      obs: obs,
      discord: discord,
      spotify: spotify,
      teams: teams,
      streamlabs: streamlabs,
      slack: slack,
      windows: windows,
      stats: stats,
    );
    if (_matches(actual, fb.condition, fb.value)) return fb;
  }
  return null;
}

bool _matches(String? actual, String condition, String? expected) {
  final a = (actual ?? '').trim();
  final e = (expected ?? '').trim();
  final isTruthy = a.toLowerCase() == 'true' || a == '1';
  switch (condition.toLowerCase()) {
    case 'true':
      return isTruthy;
    case 'false':
      return actual != null && !isTruthy;
    case 'eq':
      return a.toLowerCase() == e.toLowerCase();
    case 'neq':
      return a.toLowerCase() != e.toLowerCase();
    case 'contains':
      return e.isNotEmpty && a.toLowerCase().contains(e.toLowerCase());
    default:
      return isTruthy;
  }
}

Map<String, dynamic> _customVarsFrom(SignalRService signalR) {
  final raw = signalR.stateOf('ReceiveVariablesState')['values'];
  return raw is Map ? Map<String, dynamic>.from(raw) : const {};
}

/// Atalho que lê todos os signals ao vivo direto do [SignalRService] (reativo dentro de Watch).
String resolveButtonVariables(String text, SignalRService signalR) {
  if (!text.contains(r'$(')) return text;
  // Lê apenas o necessário para não criar assinaturas de sinal à toa quando não usado.
  final lower = text.toLowerCase();
  return resolveVariablesFromSources(
    text,
    customVars: _customVarsFrom(signalR),
    obs: lower.contains('obs.') ? signalR.obsState.value : const {},
    discord: lower.contains('discord.') ? signalR.discordState.value : const {},
    spotify: lower.contains('spotify.') ? signalR.stateOf('ReceiveSpotifyState') : const {},
    teams: lower.contains('teams.') ? signalR.stateOf('ReceiveTeamsState') : const {},
    streamlabs: lower.contains('streamlabs.') ? signalR.stateOf('ReceiveStreamlabsState') : const {},
    slack: lower.contains('slack.') ? signalR.stateOf('ReceiveSlackState') : const {},
    windows: lower.contains('windows.') ? signalR.stateOf('ReceiveWindowsState') : const {},
    stats: (lower.contains(r'$(cpu)') || lower.contains(r'$(ram)') || lower.contains(r'$(gpu)'))
        ? signalR.systemStats.value
        : null,
  );
}

/// Avalia os feedbacks de um botão contra o estado ao vivo do [SignalRService].
ButtonFeedback? evaluateButtonFeedbacks(List<ButtonFeedback> feedbacks, SignalRService signalR) {
  if (feedbacks.isEmpty) return null;
  final sources = feedbacks.map((f) => f.source.toLowerCase()).toList();
  bool any(String prefix) => sources.any((s) => s.startsWith(prefix));
  return evaluateFeedbacksFromSources(
    feedbacks,
    customVars: _customVarsFrom(signalR),
    obs: any('obs.') ? signalR.obsState.value : const {},
    discord: any('discord.') ? signalR.discordState.value : const {},
    spotify: any('spotify.') ? signalR.stateOf('ReceiveSpotifyState') : const {},
    teams: any('teams.') ? signalR.stateOf('ReceiveTeamsState') : const {},
    streamlabs: any('streamlabs.') ? signalR.stateOf('ReceiveStreamlabsState') : const {},
    slack: any('slack.') ? signalR.stateOf('ReceiveSlackState') : const {},
    windows: any('windows.') ? signalR.stateOf('ReceiveWindowsState') : const {},
    stats: sources.any((s) => s == 'cpu' || s == 'ram' || s == 'gpu')
        ? signalR.systemStats.value
        : null,
  );
}
