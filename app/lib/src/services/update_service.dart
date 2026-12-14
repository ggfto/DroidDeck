import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:package_info_plus/package_info_plus.dart';
import 'package:path_provider/path_provider.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:signals_flutter/signals_flutter.dart';
import 'package:url_launcher/url_launcher.dart';

/// Aviso de atualização do APK: consulta a última release no GitHub (no máximo uma vez
/// por dia), compara com a versão instalada e, se houver novidade, o deck mostra um
/// banner para baixar e instalar pelo instalador do Android. O PC já se atualiza
/// sozinho pelo Velopack; este é o equivalente no celular.
class UpdateService {
  static const _apiUrl = 'https://api.github.com/repos/ggfto/DroidDeck/releases/latest';
  static const _releasesPage = 'https://github.com/ggfto/DroidDeck/releases/latest';
  static const _channel = MethodChannel('droiddeck/updater');
  static const _lastCheckKey = 'update_last_check';
  static const _cachedVersionKey = 'update_cached_version';
  static const _cachedUrlKey = 'update_cached_url';
  static const _dismissedKey = 'update_dismissed_version';
  static const _checkInterval = Duration(hours: 24);

  /// (versão da release, URL do APK) quando há atualização não dispensada.
  final updateAvailable = signal<({String version, String apkUrl})?>(null);
  final downloading = signal(false);
  final downloadProgress = signal<double?>(null);

  Future<void> check({bool force = false}) async {
    // No navegador quem serve o app é o PC, sempre na versão dele: nada a atualizar.
    if (kIsWeb) return;
    try {
      final prefs = await SharedPreferences.getInstance();
      final now = DateTime.now();
      if (!force) {
        final last = prefs.getInt(_lastCheckKey) ?? 0;
        if (now.millisecondsSinceEpoch - last < _checkInterval.inMilliseconds) {
          final cached = prefs.getString(_cachedVersionKey);
          final url = prefs.getString(_cachedUrlKey);
          if (cached != null && url != null) await _applyIfNewer(cached, url, prefs);
          return;
        }
      }
      final dio = Dio(BaseOptions(headers: {'User-Agent': 'DroidDeck-Android'}));
      final resp = await dio.get<Map<String, dynamic>>(_apiUrl);
      await prefs.setInt(_lastCheckKey, now.millisecondsSinceEpoch);
      final tag = '${resp.data?['tag_name'] ?? ''}'.replaceFirst('v', '');
      String? apkUrl;
      for (final asset in (resp.data?['assets'] as List? ?? const [])) {
        if (asset is Map && asset['name'] == 'DroidDeck.apk') {
          apkUrl = '${asset['browser_download_url']}';
        }
      }
      if (tag.isEmpty || apkUrl == null) return;
      await prefs.setString(_cachedVersionKey, tag);
      await prefs.setString(_cachedUrlKey, apkUrl);
      await _applyIfNewer(tag, apkUrl, prefs);
    } catch (_) {
      // Sem rede ou GitHub fora do ar: o aviso só não aparece; tenta de novo amanhã.
    }
  }

  Future<void> _applyIfNewer(String latest, String apkUrl, SharedPreferences prefs) async {
    final info = await PackageInfo.fromPlatform();
    if (isNewerVersion(latest, info.version) && prefs.getString(_dismissedKey) != latest) {
      updateAvailable.value = (version: latest, apkUrl: apkUrl);
    }
  }

  /// Esconde o banner desta versão (volta a aparecer na próxima).
  Future<void> dismiss() async {
    final version = updateAvailable.value?.version;
    updateAvailable.value = null;
    if (version != null) {
      final prefs = await SharedPreferences.getInstance();
      await prefs.setString(_dismissedKey, version);
    }
  }

  /// Baixa o APK da release e abre o instalador do Android. Sem permissão de instalar
  /// pacotes, o canal nativo abre os ajustes do Android e devolve "settings" — aí é
  /// só voltar e tocar de novo. Qualquer outra falha abre a página da release.
  Future<void> downloadAndInstall() async {
    final upd = updateAvailable.value;
    if (upd == null || downloading.value) return;
    downloading.value = true;
    downloadProgress.value = 0;
    try {
      final dir = await getApplicationCacheDirectory();
      final file = File('${dir.path}/droiddeck-update.apk');
      final dio = Dio();
      await dio.download(upd.apkUrl, file.path, onReceiveProgress: (received, total) {
        if (total > 0) downloadProgress.value = received / total;
      });
      final result = await _channel.invokeMethod<String>('installApk', {'path': file.path});
      if (result == 'settings') return; // usuário foi pros ajustes; banner continua aí
      updateAvailable.value = null;
    } catch (_) {
      try {
        await launchUrl(Uri.parse(_releasesPage), mode: LaunchMode.externalApplication);
      } catch (_) {}
    } finally {
      downloading.value = false;
      downloadProgress.value = null;
    }
  }
}

/// Instância única usada pela página do deck (mesmo espírito de `ActionCatalog.instance`).
final updateService = UpdateService();

/// `latest` é maior que `current` comparando major.minor.patch numencialmente
/// (sufixos como `+build` e `-beta` são ignorados nesta comparação simples).
bool isNewerVersion(String latest, String current) {
  List<int> parse(String v) => v
      .replaceFirst('v', '')
      .split('+')
      .first
      .split('-')
      .first
      .split('.')
      .map((p) => int.tryParse(p) ?? 0)
      .toList();
  final a = parse(latest);
  final b = parse(current);
  for (var i = 0; i < 3; i++) {
    final x = i < a.length ? a[i] : 0;
    final y = i < b.length ? b[i] : 0;
    if (x != y) return x > y;
  }
  return false;
}
