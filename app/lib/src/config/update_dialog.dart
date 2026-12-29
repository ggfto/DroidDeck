import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/update_abi.dart';
import 'package:droiddeck/src/services/update_service.dart';
import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';

/// Abre o diálogo completo de atualização (notas da release, tamanho em MB, progresso e SHA-256).
Future<void> showAppUpdateDialog(
  BuildContext context, {
  required GithubReleaseInfo release,
  String? currentVersion,
}) {
  return showDialog<void>(
    context: context,
    barrierDismissible: false,
    builder: (_) => _AppUpdateDialog(
      release: release,
      currentVersion: currentVersion ?? updateService.currentVersion,
    ),
  );
}

class _AppUpdateDialog extends StatefulWidget {
  final GithubReleaseInfo release;
  final String currentVersion;

  const _AppUpdateDialog({
    required this.release,
    required this.currentVersion,
  });

  @override
  State<_AppUpdateDialog> createState() => _AppUpdateDialogState();
}

class _AppUpdateDialogState extends State<_AppUpdateDialog> {
  bool _downloading = false;
  double? _progress;
  int _received = 0;
  int? _total;
  String? _statusMessage;
  bool _isError = false;

  static String _fmtMb(int bytes) => '${(bytes / (1024 * 1024)).toStringAsFixed(1)} MB';

  Future<void> _startDownload() async {
    setState(() {
      _downloading = true;
      _progress = 0;
      _received = 0;
      _total = widget.release.apkSizeBytes;
      _statusMessage = tr('Baixando e verificando atualização…');
      _isError = false;
    });

    final outcome = await updateService.downloadAndInstall(
      release: widget.release,
      onProgress: (progress, received, total) {
        if (!mounted) return;
        setState(() {
          _progress = progress;
          _received = received;
          _total = total ?? widget.release.apkSizeBytes;
        });
      },
    );

    if (!mounted) return;
    setState(() {
      _downloading = false;
      _statusMessage = outcome.message;
      _isError = outcome.status == ApkInstallStatus.failed;
    });

    if (outcome.status == ApkInstallStatus.installerLaunched) {
      Navigator.of(context).pop();
    }
  }

  @override
  Widget build(BuildContext context) {
    final r = widget.release;
    final canInstallApk = isAndroidPlatform && (r.apkDownloadUrl?.isNotEmpty ?? false);
    final sizePart = r.apkSizeBytes != null ? ' · ${_fmtMb(r.apkSizeBytes!)}' : '';
    final cur = widget.currentVersion.isNotEmpty ? 'v${widget.currentVersion}' : '—';

    return AlertDialog(
      title: Row(
        children: [
          const Icon(Icons.system_update_outlined),
          const SizedBox(width: 8),
          Expanded(child: Text(tr('Nova versão {version}', {'version': r.tagName}))),
        ],
      ),
      content: SizedBox(
        width: 400,
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                '${tr('Atual: {current} → Nova: {latest}', {'current': cur, 'latest': r.tagName})}$sizePart',
                style: Theme.of(context).textTheme.bodySmall,
              ),
              if (r.releaseNotes.isNotEmpty) ...[
                const SizedBox(height: 12),
                Text(tr('Novidades'), style: Theme.of(context).textTheme.titleSmall),
                const SizedBox(height: 4),
                Text(r.releaseNotes, style: const TextStyle(fontSize: 13)),
              ],
              if (_downloading) ...[
                const SizedBox(height: 16),
                LinearProgressIndicator(value: _progress),
                const SizedBox(height: 6),
                Text(
                  _total != null && _total! > 0
                      ? '${_fmtMb(_received)} / ${_fmtMb(_total!)} (${((_progress ?? 0) * 100).toStringAsFixed(0)}%)'
                      : tr('Baixado: {size}', {'size': _fmtMb(_received)}),
                  style: Theme.of(context).textTheme.bodySmall,
                ),
              ],
              if (_statusMessage != null && !_downloading) ...[
                const SizedBox(height: 12),
                Text(
                  _statusMessage!,
                  style: TextStyle(
                    fontSize: 13,
                    color: _isError
                        ? Theme.of(context).colorScheme.error
                        : Theme.of(context).colorScheme.primary,
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
      actions: [
        if (!_downloading) ...[
          TextButton(
            onPressed: () async {
              await updateService.dismiss(r);
              if (context.mounted) Navigator.of(context).pop();
            },
            child: Text(tr('Ignorar')),
          ),
          TextButton(
            onPressed: () => Navigator.of(context).pop(),
            child: Text(tr('Depois')),
          ),
          if (canInstallApk)
            FilledButton.icon(
              onPressed: _startDownload,
              icon: const Icon(Icons.download, size: 18),
              label: Text(tr('Atualizar agora')),
            )
          else if (r.htmlUrl.isNotEmpty)
            FilledButton.icon(
              onPressed: () async {
                await launchUrl(Uri.parse(r.htmlUrl), mode: LaunchMode.externalApplication);
                if (context.mounted) Navigator.of(context).pop();
              },
              icon: const Icon(Icons.open_in_new, size: 18),
              label: Text(tr('Abrir no GitHub')),
            ),
        ],
      ],
    );
  }
}
