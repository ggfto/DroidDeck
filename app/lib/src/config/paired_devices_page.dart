import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

/// Tela de gerenciamento de dispositivos pareados e segurança TLS local (somente PC).
class PairedDevicesPage extends StatefulWidget {
  const PairedDevicesPage({super.key});

  @override
  State<PairedDevicesPage> createState() => _PairedDevicesPageState();
}

class _PairedDevicesPageState extends State<PairedDevicesPage> {
  bool _loading = true;
  String? _error;
  List<Map<String, dynamic>> _devices = [];
  bool _httpsEnabled = false;
  int _httpsPort = 0;
  String? _certFingerprint;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final data = await Injector.get<DroidDeckClient>().getJson('/api/devices');
      if (!mounted) return;
      if (data is Map) {
        final raw = data['devices'] as List? ?? const [];
        setState(() {
          _devices = [
            for (final item in raw)
              if (item is Map) Map<String, dynamic>.from(item),
          ];
          _httpsEnabled = data['httpsEnabled'] == true;
          _httpsPort = (data['httpsPort'] as num?)?.toInt() ?? 0;
          _certFingerprint = data['certFingerprint'] as String?;
          _loading = false;
        });
      }
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = friendlyError(e);
        _loading = false;
      });
    }
  }

  Future<void> _rename(Map<String, dynamic> device) async {
    final ctrl = TextEditingController(text: '${device['name'] ?? ''}');
    final next = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(tr('Renomear dispositivo')),
        content: TextField(controller: ctrl, autofocus: true),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: Text(tr('Cancelar'))),
          FilledButton(
            onPressed: () => Navigator.pop(ctx, ctrl.text.trim()),
            child: Text(tr('Salvar')),
          ),
        ],
      ),
    );
    if (next == null || next.isEmpty) return;
    try {
      await Injector.get<DroidDeckClient>().putJson('/api/devices/${device['id']}', {'name': next});
      await _load();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(friendlyError(e))));
    }
  }

  Future<void> _revoke(Map<String, dynamic> device) async {
    final name = '${device['name'] ?? tr('Dispositivo')}';
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(tr('Revogar acesso?')),
        content: Text(tr('O aparelho "{name}" será desconectado na hora e precisará ler o QR de novo para voltar.', {'name': name})),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: Text(tr('Cancelar'))),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: Theme.of(ctx).colorScheme.error),
            onPressed: () => Navigator.pop(ctx, true),
            child: Text(tr('Revogar')),
          ),
        ],
      ),
    );
    if (ok != true) return;
    try {
      await Injector.get<DroidDeckClient>().deleteJson('/api/devices/${device['id']}');
      await _load();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(friendlyError(e))));
    }
  }

  Future<void> _rotateMaster() async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(tr('Trocar chave mestra?')),
        content: Text(tr('QRs antigos e aparelhos sem chave própria deixarão de conectar. Dispositivos listados aqui continuam funcionando normalmente.')),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: Text(tr('Cancelar'))),
          FilledButton(
            onPressed: () => Navigator.pop(ctx, true),
            child: Text(tr('Trocar chave')),
          ),
        ],
      ),
    );
    if (ok != true) return;
    try {
      final res = await Injector.get<DroidDeckClient>().postJson('/api/devices/rotate-master', {});
      if (res is Map && res['key'] is String && (res['key'] as String).isNotEmpty) {
        final newKey = res['key'] as String;
        final client = Injector.get<DroidDeckClient>();
        client.setApiKey(newKey);
        await Injector.get<SignalRService>().updateUrl(client.currentBaseUrl, apiKey: newKey);
      }
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(tr('Chave mestra atualizada.'))),
      );
      await _load();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(friendlyError(e))));
    }
  }

  IconData _platformIcon(String platform) => switch (platform.toLowerCase()) {
        'android' => Icons.android,
        'ios' => Icons.phone_iphone,
        'web' => Icons.language,
        _ => Icons.devices,
      };

  String _formatDate(Object? raw) {
    final dt = DateTime.tryParse('${raw ?? ''}')?.toLocal();
    if (dt == null) return '—';
    String two(int n) => n.toString().padLeft(2, '0');
    return '${two(dt.day)}/${two(dt.month)} ${two(dt.hour)}:${two(dt.minute)}';
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Scaffold(
      appBar: AppBar(
        title: Text(tr('Dispositivos pareados')),
        actions: [
          IconButton(
            icon: const Icon(Icons.refresh),
            tooltip: tr('Atualizar'),
            onPressed: _load,
          ),
        ],
      ),
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 640),
          child: _loading
              ? const Center(child: CircularProgressIndicator())
              : _error != null
                  ? Padding(
                      padding: const EdgeInsets.all(24),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Text(_error!, textAlign: TextAlign.center),
                          const SizedBox(height: 12),
                          FilledButton(onPressed: _load, child: Text(tr('Tentar novamente'))),
                        ],
                      ),
                    )
                  : ListView(
                      padding: const EdgeInsets.all(16),
                      children: [
                        Card(
                          child: Padding(
                            padding: const EdgeInsets.all(16),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Row(
                                  children: [
                                    Icon(
                                      _httpsEnabled ? Icons.lock_outline : Icons.lock_open_outlined,
                                      color: _httpsEnabled ? Colors.green.shade400 : scheme.onSurfaceVariant,
                                    ),
                                    const SizedBox(width: 8),
                                    Expanded(
                                      child: Text(
                                        _httpsEnabled
                                            ? tr('HTTPS local ativo (porta {port})', {'port': _httpsPort})
                                            : tr('HTTPS local desativado'),
                                        style: Theme.of(context).textTheme.titleSmall,
                                      ),
                                    ),
                                  ],
                                ),
                                if (_certFingerprint != null) ...[
                                  const SizedBox(height: 8),
                                  Text(
                                    tr('Fingerprint SHA-256 (embutido no QR para pinning):'),
                                    style: TextStyle(fontSize: 12, color: scheme.onSurfaceVariant),
                                  ),
                                  const SizedBox(height: 4),
                                  InkWell(
                                    onTap: () {
                                      Clipboard.setData(ClipboardData(text: _certFingerprint!));
                                      ScaffoldMessenger.of(context).showSnackBar(
                                        SnackBar(content: Text(tr('Fingerprint copiado.'))),
                                      );
                                    },
                                    child: Text(
                                      _certFingerprint!,
                                      style: const TextStyle(fontFamily: 'monospace', fontSize: 11),
                                    ),
                                  ),
                                ],
                              ],
                            ),
                          ),
                        ),
                        const SizedBox(height: 12),
                        if (_devices.isEmpty)
                          Padding(
                            padding: const EdgeInsets.symmetric(vertical: 24),
                            child: Text(
                              tr('Nenhum dispositivo com chave individual pareado ainda. Pareie pelo QR para criar uma chave própria por aparelho.'),
                              style: TextStyle(color: scheme.onSurfaceVariant),
                              textAlign: TextAlign.center,
                            ),
                          )
                        else
                          for (final d in _devices)
                            Card(
                              child: ListTile(
                                leading: Icon(_platformIcon('${d['platform'] ?? ''}')),
                                title: Text('${d['name'] ?? tr('Dispositivo')}'),
                                subtitle: Text(
                                  tr('Último acesso: {when} · {ip}', {
                                    'when': _formatDate(d['lastSeenAt']),
                                    'ip': '${d['lastIp'] ?? '—'}',
                                  }),
                                ),
                                trailing: Row(
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    IconButton(
                                      icon: const Icon(Icons.edit_outlined),
                                      tooltip: tr('Renomear'),
                                      onPressed: () => _rename(d),
                                    ),
                                    IconButton(
                                      icon: Icon(Icons.link_off, color: scheme.error),
                                      tooltip: tr('Revogar'),
                                      onPressed: () => _revoke(d),
                                    ),
                                  ],
                                ),
                              ),
                            ),
                        const Divider(height: 32),
                        ListTile(
                          contentPadding: EdgeInsets.zero,
                          leading: const Icon(Icons.key_outlined),
                          title: Text(tr('Trocar chave mestra')),
                          subtitle: Text(tr('Invalida QRs antigos e clientes legados sem afetar os dispositivos acima.')),
                          trailing: OutlinedButton(
                            onPressed: _rotateMaster,
                            child: Text(tr('Trocar chave')),
                          ),
                        ),
                      ],
                    ),
        ),
      ),
    );
  }
}
