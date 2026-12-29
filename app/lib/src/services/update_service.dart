import 'dart:convert';
import 'dart:io';

import 'package:droiddeck/core/core.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:package_info_plus/package_info_plus.dart';
import 'package:path_provider/path_provider.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:url_launcher/url_launcher.dart';

import 'update_abi.dart';

/// Parser e comparador SemVer (suporta `v1.2.3`, `1.2.3+4`, `1.2.3-beta.1`).
@immutable
class AppSemVer implements Comparable<AppSemVer> {
  const AppSemVer(
    this.major,
    this.minor,
    this.patch, {
    this.preRelease,
  });

  final int major;
  final int minor;
  final int patch;
  final String? preRelease;

  static AppSemVer? tryParse(String raw) {
    final cleaned = raw.trim().replaceFirst(RegExp(r'^[vV]'), '');
    final withoutBuild = cleaned.split('+').first;
    final dashIdx = withoutBuild.indexOf('-');
    final core = dashIdx >= 0 ? withoutBuild.substring(0, dashIdx) : withoutBuild;
    final pre = dashIdx >= 0 ? withoutBuild.substring(dashIdx + 1) : null;

    final parts = core.split('.');
    if (parts.length < 2 || parts.length > 3) return null;
    final major = int.tryParse(parts[0]);
    final minor = int.tryParse(parts[1]);
    final patch = parts.length == 3 ? int.tryParse(parts[2]) : 0;
    if (major == null || minor == null || patch == null) return null;

    return AppSemVer(
      major,
      minor,
      patch,
      preRelease: (pre != null && pre.isNotEmpty) ? pre : null,
    );
  }

  @override
  int compareTo(AppSemVer other) {
    if (major != other.major) return major.compareTo(other.major);
    if (minor != other.minor) return minor.compareTo(other.minor);
    if (patch != other.patch) return patch.compareTo(other.patch);
    // Estável > pré-release da mesma versão base.
    if (preRelease == null && other.preRelease != null) return 1;
    if (preRelease != null && other.preRelease == null) return -1;
    if (preRelease != null && other.preRelease != null) {
      return preRelease!.compareTo(other.preRelease!);
    }
    return 0;
  }

  bool operator >(AppSemVer other) => compareTo(other) > 0;

  @override
  String toString() =>
      preRelease != null ? '$major.$minor.$patch-$preRelease' : '$major.$minor.$patch';
}

/// Dados da última release no GitHub (notas, APK adequado à ABI e URL do SHA256SUMS).
@immutable
class GithubReleaseInfo {
  const GithubReleaseInfo({
    required this.tagName,
    required this.version,
    required this.releaseNotes,
    required this.htmlUrl,
    this.apkDownloadUrl,
    this.apkFileName,
    this.apkSizeBytes,
    this.checksumAssetUrl,
  });

  final String tagName;
  final AppSemVer version;
  final String releaseNotes;
  final String htmlUrl;
  final String? apkDownloadUrl;
  final String? apkFileName;
  final int? apkSizeBytes;
  final String? checksumAssetUrl;

  String get versionLabel => version.toString();

  static GithubReleaseInfo? fromGithubJson(
    Map<String, dynamic> json, {
    String? preferredAbi,
  }) {
    final tag = (json['tag_name'] as String? ?? '').trim();
    final ver = AppSemVer.tryParse(tag);
    if (ver == null) return null;

    final assets = (json['assets'] as List<dynamic>? ?? const [])
        .whereType<Map>()
        .map((e) => Map<String, dynamic>.from(e))
        .toList();

    final apkAssets = <Map<String, dynamic>>[];
    Map<String, dynamic>? checksumAsset;
    for (final a in assets) {
      final name = (a['name'] as String? ?? '').toLowerCase();
      if (name.endsWith('.apk')) {
        apkAssets.add(a);
      } else if (name.contains('sha256')) {
        checksumAsset = a;
      }
    }

    Map<String, dynamic>? apkAsset;
    final abiToken = preferredAbi?.toLowerCase();
    if (abiToken != null && abiToken.isNotEmpty) {
      for (final a in apkAssets) {
        if ((a['name'] as String? ?? '').toLowerCase().contains(abiToken)) {
          apkAsset = a;
          break;
        }
      }
    }
    apkAsset ??= apkAssets.where((a) {
      final n = (a['name'] as String? ?? '').toLowerCase();
      return n == 'droiddeck.apk' || n.contains('universal');
    }).firstOrNull;
    apkAsset ??= apkAssets.firstOrNull;

    return GithubReleaseInfo(
      tagName: tag,
      version: ver,
      releaseNotes: (json['body'] as String? ?? '').trim(),
      htmlUrl: (json['html_url'] as String? ?? '').trim(),
      apkDownloadUrl: apkAsset?['browser_download_url'] as String?,
      apkFileName: apkAsset?['name'] as String?,
      apkSizeBytes: (apkAsset?['size'] as num?)?.toInt(),
      checksumAssetUrl: checksumAsset?['browser_download_url'] as String?,
    );
  }

  Map<String, dynamic> toCacheJson() => {
        'tag_name': tagName,
        'body': releaseNotes,
        'html_url': htmlUrl,
        'assets': [
          if (apkDownloadUrl != null)
            {
              'name': apkFileName ?? 'DroidDeck.apk',
              'browser_download_url': apkDownloadUrl,
              if (apkSizeBytes != null) 'size': apkSizeBytes,
            },
          if (checksumAssetUrl != null)
            {
              'name': 'SHA256SUMS.txt',
              'browser_download_url': checksumAssetUrl,
            },
        ],
      };
}

enum UpdateCheckStatus {
  upToDate,
  updateAvailable,
  unsupportedPlatform,
  error,
}

@immutable
class UpdateCheckResult {
  const UpdateCheckResult({
    required this.status,
    required this.currentVersion,
    this.latestRelease,
    this.message,
  });

  final UpdateCheckStatus status;
  final String currentVersion;
  final GithubReleaseInfo? latestRelease;
  final String? message;
}

enum ApkInstallStatus {
  installerLaunched,
  permissionRequired,
  failed,
}

@immutable
class ApkInstallOutcome {
  const ApkInstallOutcome({required this.status, required this.message});

  final ApkInstallStatus status;
  final String message;
}

/// Aviso e instalador de atualização no celular: consulta a última release no GitHub
/// (automaticamente no máximo uma vez a cada 24h, ou sob demanda nas Configurações),
/// mostra notas da versão, verifica SHA-256 antes de instalar e abre o instalador do Android.
/// No PC Windows, o próprio Velopack continua atualizando em segundo plano.
class UpdateService {
  static const _apiUrl = 'https://api.github.com/repos/ggfto/DroidDeck/releases/latest';
  static const _releasesPage = 'https://github.com/ggfto/DroidDeck/releases/latest';
  static const _channel = MethodChannel('droiddeck/updater');
  static const _lastCheckKey = 'update_last_check';
  static const _cachedReleaseKey = 'update_cached_release_json';
  static const _dismissedKey = 'update_dismissed_version';
  static const _checkInterval = Duration(hours: 24);

  /// Release disponível (não ignorada) para o banner no topo do deck.
  final updateAvailable = signal<GithubReleaseInfo?>(null);
  final downloading = signal(false);
  final downloadProgress = signal<double?>(null);
  String _currentVersion = '';

  String get currentVersion => _currentVersion;

  Future<String> getCurrentVersionLabel() async {
    if (_currentVersion.isNotEmpty) return _currentVersion;
    try {
      final info = await PackageInfo.fromPlatform();
      _currentVersion = info.version;
      return info.version;
    } catch (_) {
      return '0.0.0';
    }
  }

  /// Checa atualizações. Com `force: false`, respeita o intervalo de 24h usando o cache local.
  /// Quando `notifyPc` é true e há checagem manual ou nova versão descoberta, avisa o PC para
  /// checar o Velopack também — mantendo PC e celular sincronizados no mesmo ciclo de 24h.
  Future<UpdateCheckResult> check({
    bool force = false,
    bool includeDismissed = false,
    bool notifyPc = true,
  }) async {
    final current = await getCurrentVersionLabel();
    // No navegador quem serve o app é o PC, sempre na versão dele: nada a atualizar.
    if (kIsWeb) {
      return UpdateCheckResult(
        status: UpdateCheckStatus.unsupportedPlatform,
        currentVersion: current,
      );
    }

    if (force && notifyPc) _triggerPcCheck();

    try {
      final prefs = await SharedPreferences.getInstance();
      final now = DateTime.now();
      GithubReleaseInfo? release;

      if (!force) {
        final last = prefs.getInt(_lastCheckKey) ?? 0;
        if (now.millisecondsSinceEpoch - last < _checkInterval.inMilliseconds) {
          final rawCached = prefs.getString(_cachedReleaseKey);
          if (rawCached != null && rawCached.isNotEmpty) {
            release = GithubReleaseInfo.fromGithubJson(
              Map<String, dynamic>.from(jsonDecode(rawCached) as Map),
              preferredAbi: currentAndroidAbi,
            );
          }
          if (release != null) {
            return _evaluateRelease(release, current, prefs, includeDismissed: includeDismissed);
          }
          // Ainda dentro das 24h sem cache válido: não consulta a API até vencer o intervalo.
          if (last > 0) {
            return UpdateCheckResult(status: UpdateCheckStatus.upToDate, currentVersion: current);
          }
        }
      }

      final dio = Dio(BaseOptions(
        connectTimeout: const Duration(seconds: 10),
        receiveTimeout: const Duration(seconds: 12),
        headers: {
          'Accept': 'application/vnd.github+json',
          'User-Agent': 'DroidDeck-App-Updater',
        },
      ));
      final resp = await dio.get<Map<String, dynamic>>(_apiUrl);
      await prefs.setInt(_lastCheckKey, now.millisecondsSinceEpoch);
      final data = resp.data;
      if (data == null) {
        return UpdateCheckResult(
          status: UpdateCheckStatus.error,
          currentVersion: current,
          message: tr('Não foi possível verificar atualizações.'),
        );
      }

      release = GithubReleaseInfo.fromGithubJson(data, preferredAbi: currentAndroidAbi);
      if (release == null) {
        return UpdateCheckResult(
          status: UpdateCheckStatus.error,
          currentVersion: current,
          message: tr('Não foi possível verificar atualizações.'),
        );
      }

      await prefs.setString(_cachedReleaseKey, jsonEncode(release.toCacheJson()));
      final res = _evaluateRelease(release, current, prefs, includeDismissed: includeDismissed);
      if (notifyPc && !force && res.status == UpdateCheckStatus.updateAvailable) {
        _triggerPcCheck();
      }
      return res;
    } catch (_) {
      return UpdateCheckResult(
        status: UpdateCheckStatus.error,
        currentVersion: current,
        message: tr('Não foi possível verificar atualizações.'),
      );
    }
  }

  UpdateCheckResult _evaluateRelease(
    GithubReleaseInfo release,
    String current,
    SharedPreferences prefs, {
    required bool includeDismissed,
  }) {
    if (!isNewerVersion(release.versionLabel, current)) {
      updateAvailable.value = null;
      return UpdateCheckResult(
        status: UpdateCheckStatus.upToDate,
        currentVersion: current,
        latestRelease: release,
      );
    }
    final dismissed = prefs.getString(_dismissedKey);
    if (!includeDismissed && (dismissed == release.versionLabel || dismissed == release.tagName)) {
      return UpdateCheckResult(
        status: UpdateCheckStatus.upToDate,
        currentVersion: current,
        latestRelease: release,
      );
    }
    updateAvailable.value = release;
    return UpdateCheckResult(
      status: UpdateCheckStatus.updateAvailable,
      currentVersion: current,
      latestRelease: release,
    );
  }

  void _triggerPcCheck() {
    try {
      Injector.get<DroidDeckClient>().postJson('/api/system/check-updates').catchError((_) => null);
    } catch (_) {
      // Sem PC pareado ainda ou rodando em teste: ignora silenciosamente.
    }
  }

  /// Esconde o aviso desta versão (volta a aparecer na próxima).
  Future<void> dismiss([GithubReleaseInfo? release]) async {
    final target = release ?? updateAvailable.value;
    updateAvailable.value = null;
    if (target != null) {
      final prefs = await SharedPreferences.getInstance();
      await prefs.setString(_dismissedKey, target.versionLabel);
    }
  }

  /// Baixa o APK da release, valida o SHA-256 (se publicado em `SHA256SUMS.txt`) e abre o
  /// instalador do Android. Em caso de falha na verificação, apaga o arquivo por segurança.
  Future<ApkInstallOutcome> downloadAndInstall({
    GithubReleaseInfo? release,
    void Function(double? progress, int receivedBytes, int? totalBytes)? onProgress,
  }) async {
    final upd = release ?? updateAvailable.value;
    if (upd == null || downloading.value) {
      return ApkInstallOutcome(
        status: ApkInstallStatus.failed,
        message: tr('Nenhuma atualização disponível para baixar.'),
      );
    }
    final apkUrl = upd.apkDownloadUrl;
    if (!isAndroidPlatform || apkUrl == null || apkUrl.isEmpty) {
      try {
        await launchUrl(
          Uri.parse(upd.htmlUrl.isNotEmpty ? upd.htmlUrl : _releasesPage),
          mode: LaunchMode.externalApplication,
        );
      } catch (_) {}
      return ApkInstallOutcome(
        status: ApkInstallStatus.installerLaunched,
        message: tr('Página da atualização aberta no navegador.'),
      );
    }

    downloading.value = true;
    downloadProgress.value = 0;
    try {
      final dio = Dio(BaseOptions(headers: {'User-Agent': 'DroidDeck-App-Updater'}));

      String? expectedSha256;
      if (upd.checksumAssetUrl != null && upd.checksumAssetUrl!.isNotEmpty) {
        expectedSha256 = await _fetchExpectedSha256(
          dio,
          upd.checksumAssetUrl!,
          upd.apkFileName ?? 'DroidDeck.apk',
        );
      }

      final dir = await getApplicationCacheDirectory();
      final safeName =
          (upd.apkFileName ?? 'droiddeck-update.apk').replaceAll(RegExp(r'[^a-zA-Z0-9._-]'), '_');
      final file = File('${dir.path}/$safeName');

      await dio.download(
        apkUrl,
        file.path,
        onReceiveProgress: (received, total) {
          final p = total > 0 ? (received / total).clamp(0.0, 1.0) : null;
          downloadProgress.value = p;
          onProgress?.call(p, received, total > 0 ? total : upd.apkSizeBytes);
        },
      );

      if (expectedSha256 != null) {
        final actual = await computeFileSha256(file.path);
        if (actual == null || actual != expectedSha256.toLowerCase()) {
          if (await file.exists()) await file.delete();
          return ApkInstallOutcome(
            status: ApkInstallStatus.failed,
            message: tr('Falha na verificação SHA-256 do APK. Instalação cancelada por segurança.'),
          );
        }
      }

      final result = await _channel.invokeMethod<String>('installApk', {'path': file.path});
      if (result == 'settings') {
        return ApkInstallOutcome(
          status: ApkInstallStatus.permissionRequired,
          message: tr('Autorize "Instalar apps desconhecidos" nas configurações do Android e toque em Atualizar novamente.'),
        );
      }
      updateAvailable.value = null;
      return ApkInstallOutcome(
        status: ApkInstallStatus.installerLaunched,
        message: tr('Instalador do Android aberto.'),
      );
    } catch (_) {
      return ApkInstallOutcome(
        status: ApkInstallStatus.failed,
        message: tr('Erro ao baixar a atualização. Você pode abrir a página no GitHub.'),
      );
    } finally {
      downloading.value = false;
      downloadProgress.value = null;
    }
  }

  Future<String?> _fetchExpectedSha256(Dio dio, String url, String fileName) async {
    try {
      final resp = await dio.get<String>(
        url,
        options: Options(
          responseType: ResponseType.plain,
          receiveTimeout: const Duration(seconds: 10),
        ),
      );
      if (resp.statusCode != 200 || resp.data == null) return null;
      return parseSha256FromChecksums(resp.data!, fileName);
    } catch (_) {
      return null;
    }
  }

  /// Extrai o hash SHA-256 (64 caracteres hex) correspondente a [fileName] de um `SHA256SUMS.txt`.
  static String? parseSha256FromChecksums(String text, String fileName) {
    final lowerTarget = fileName.trim().toLowerCase();
    for (final line in text.split('\n')) {
      final trimmed = line.trim();
      if (trimmed.isEmpty) continue;
      final match = RegExp(r'^([a-fA-F0-9]{64})\s+\*?(.+)$').firstMatch(trimmed);
      if (match != null) {
        final hash = match.group(1)!.toLowerCase();
        final name = match.group(2)!.trim().toLowerCase();
        if (lowerTarget.isEmpty || name == lowerTarget || name.endsWith('/$lowerTarget')) {
          return hash;
        }
      }
    }
    return null;
  }
}

/// Instância única usada pelo deck e pelas Configurações.
final updateService = UpdateService();

/// `latest` é maior que `current` segundo SemVer (incluindo pré-releases).
bool isNewerVersion(String latest, String current) {
  final a = AppSemVer.tryParse(latest);
  final b = AppSemVer.tryParse(current);
  if (a != null && b != null) return a > b;
  return false;
}
