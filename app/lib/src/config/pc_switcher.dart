import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/connection/pinned_http.dart';
import 'package:droiddeck/src/connection/usb_route.dart';
import 'package:droiddeck/src/connection/pc_store.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/foundation.dart' show defaultTargetPlatform, kIsWeb, TargetPlatform;
import 'package:flutter/material.dart';

/// Troca o PC em uso e reabre o app nele (deck, catálogo e estados vêm do novo PC).
Future<void> switchToPc(BuildContext context, SavedPc pc) async {
  await PcStore.select(pc);
  final baseUrl = await UsbRoute.pick(pc.baseUrl, apiKey: pc.apiKey);
  final client = Injector.get<DroidDeckClient>();
  client.setBaseUrl(baseUrl);
  client.setApiKey(pc.apiKey);
  await Injector.get<SignalRService>().updateUrl(baseUrl, apiKey: pc.apiKey);
  if (!pc.usesHttps && !baseUrl.contains('127.0.0.1')) {
    tryUpgradeToHttps(pc);
  }
  if (context.mounted) {
    Navigator.of(context).pushNamedAndRemoveUntil('/home', (_) => false);
  }
}

/// Tenta promover automaticamente um PC ja pareado em HTTP (4787) para HTTPS pinado (4788)
/// + chave individual do aparelho (TOFU sobre a sessao ja autenticada). Se a porta HTTPS
/// estiver bloqueada no firewall ou o PC for antigo, mantem o HTTP sem afetar o uso.
Future<SavedPc?> tryUpgradeToHttps(SavedPc pc) async {
  if (kIsWeb || pc.usesHttps) return null;
  final apiKey = pc.apiKey;
  if (apiKey == null || apiKey.isEmpty) return null;
  if (pc.ip == '127.0.0.1' || pc.ip.toLowerCase() == 'localhost') return null;

  try {
    final infoResp = await Dio(BaseOptions(
      connectTimeout: const Duration(seconds: 3),
      receiveTimeout: const Duration(seconds: 3),
      headers: {'X-API-KEY': apiKey},
    )).get('http://${pc.ip}:${pc.port}/api/system/info');

    if (infoResp.data is! Map) return null;
    final info = Map<String, dynamic>.from(infoResp.data as Map);
    final httpsPortNum = (info['httpsPort'] as num?)?.toInt() ?? 0;
    final fp = (info['certFingerprint'] as String? ?? '').trim();
    if (httpsPortNum <= 0 || fp.length < 64) return null;

    final httpsPort = '$httpsPortNum';
    final platformName = switch (defaultTargetPlatform) {
      TargetPlatform.android => 'android',
      TargetPlatform.iOS => 'ios',
      _ => 'mobile',
    };
    final deviceLabel = platformName == 'ios' ? 'iPhone / iPad' : 'Android';

    // Ativa o pin SHA-256 temporariamente para testar a porta HTTPS.
    PinnedTls.setActivePin(host: pc.ip, fingerprintSha256: fp);
    final claimResp = await Dio(BaseOptions(
      connectTimeout: const Duration(seconds: 3),
      receiveTimeout: const Duration(seconds: 3),
      headers: {'X-API-KEY': apiKey},
    )).post('https://${pc.ip}:$httpsPort/api/pairing/claim', data: {
      'name': deviceLabel,
      'platform': platformName,
    });

    if (claimResp.data is! Map) {
      PinnedTls.setActivePin();
      return null;
    }
    final claimed = Map<String, dynamic>.from(claimResp.data as Map);
    final claimedKey = (claimed['key'] as String? ?? '').trim();
    final effectiveKey = claimedKey.isNotEmpty ? claimedKey : apiKey;

    final upgraded = await PcStore.upsert(
      ip: pc.ip,
      port: pc.port,
      apiKey: effectiveKey,
      name: pc.name,
      httpsPort: httpsPort,
      certFingerprint: fp,
    );

    // Se ainda estamos conectados neste mesmo PC, troca client + SignalR para HTTPS na hora.
    if (PcStore.currentId == upgraded.id) {
      final client = Injector.get<DroidDeckClient>();
      client.setBaseUrl(upgraded.baseUrl);
      client.setApiKey(effectiveKey);
      await Injector.get<SignalRService>().updateUrl(upgraded.baseUrl, apiKey: effectiveKey);
    }
    return upgraded;
  } catch (_) {
    // Porta 4788 fechada no firewall ou PC antigo: limpa pin e segue em HTTP normalmente.
    PinnedTls.setActivePin();
    return null;
  }
}

/// Pede o nome do PC (nome do Windows) e guarda, se o PC ainda tem o nome provisório.
Future<void> fetchPcName(SavedPc pc) async {
  if (pc.name != pc.ip && pc.name != 'PC') return;
  if (pc.usesHttps) {
    PinnedTls.setActivePin(host: pc.ip, fingerprintSha256: pc.certFingerprint);
  }
  try {
    final r = await Dio(BaseOptions(
      connectTimeout: const Duration(seconds: 3),
      receiveTimeout: const Duration(seconds: 3),
      headers: {if (pc.apiKey != null) 'X-API-Key': pc.apiKey},
    )).get('${pc.baseUrl}/api/system/info');
    final name = (r.data is Map) ? r.data['name'] as String? : null;
    if (name != null && name.isNotEmpty) await PcStore.rename(pc.id, name);
  } catch (_) {}
}

/// Botão da barra do deck para trocar de PC. Só aparece com mais de um PC pareado.
class PcMenuButton extends StatefulWidget {
  const PcMenuButton({super.key});

  @override
  State<PcMenuButton> createState() => _PcMenuButtonState();
}

class _PcMenuButtonState extends State<PcMenuButton> {
  List<SavedPc> _pcs = [];

  @override
  void initState() {
    super.initState();
    PcStore.load().then((list) {
      if (mounted) setState(() => _pcs = list);
    });
  }

  @override
  Widget build(BuildContext context) {
    if (_pcs.length < 2) return const SizedBox.shrink();
    return PopupMenuButton<SavedPc>(
      icon: const Icon(Icons.computer),
      tooltip: tr('Trocar de PC'),
      onSelected: (pc) {
        if (pc.id != PcStore.currentId) switchToPc(context, pc);
      },
      itemBuilder: (_) => [
        for (final pc in _pcs)
          PopupMenuItem(
            value: pc,
            child: ListTile(
              contentPadding: EdgeInsets.zero,
              leading: Icon(pc.id == PcStore.currentId
                  ? Icons.radio_button_checked
                  : Icons.radio_button_unchecked),
              title: Text(pc.name),
              subtitle: Text(pc.ip),
            ),
          ),
      ],
    );
  }
}
