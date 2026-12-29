import 'package:flutter/foundation.dart' show defaultTargetPlatform, kIsWeb, TargetPlatform;
import 'package:droiddeck/src/connection/constants.dart';
import 'package:droiddeck/src/connection/pinned_http.dart';
import 'package:droiddeck/src/connection/secure_key_store.dart';
import 'package:droiddeck/src/services/server_discovery_service.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/stream_deck/backup/backup_buttons.dart';
import 'package:droiddeck/src/config/integrations_page.dart';
import 'package:droiddeck/src/config/paired_devices_page.dart';
import 'package:droiddeck/src/config/triggers_page.dart';
import 'package:droiddeck/src/config/update_dialog.dart';
import 'package:droiddeck/src/services/update_service.dart';
import 'package:droiddeck/src/config/pc_switcher.dart';
import 'package:droiddeck/src/connection/pc_store.dart';
import 'package:flutter/material.dart';
import 'package:package_info_plus/package_info_plus.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'qr_scan_page.dart';
import 'appearance_settings_page.dart';
import '../welcome/welcome_page.dart';
import 'package:url_launcher/url_launcher.dart';

class ConfigPage extends StatefulWidget {
  const ConfigPage({super.key});

  @override
  ConfigPageState createState() => ConfigPageState();
}

class ConfigPageState extends State<ConfigPage> {
  final _ipController = TextEditingController();
  bool _isLoading = false;
  bool _checkingUpdate = false;
  String? _appVersion;
  String? _pcVersion;

  @override
  void initState() {
    super.initState();
    _loadIP();
    _loadVersions();
  }

  Future<void> _loadVersions() async {
    String? appVer;
    String? pcVer;
    if (!kIsWeb) {
      try {
        final info = await PackageInfo.fromPlatform();
        if (info.version.isNotEmpty) appVer = info.version;
      } catch (_) {}
    }
    try {
      final data = await Injector.get<DroidDeckClient>().getJson('/api/system/info');
      if (data is Map) {
        final v = '${data['version'] ?? ''}'.trim();
        if (v.isNotEmpty) pcVer = v;
      }
    } catch (_) {}
    if (!mounted) return;
    setState(() {
      _appVersion = appVer;
      _pcVersion = pcVer;
    });
  }

  String? _versionFooterText() {
    if (kIsWeb) {
      return _pcVersion != null ? tr('DroidDeck PC v{pc}', {'pc': _pcVersion!}) : null;
    }
    if (_appVersion != null && _pcVersion != null) {
      return tr('App v{app} · PC v{pc}', {'app': _appVersion!, 'pc': _pcVersion!});
    }
    if (_appVersion != null) return tr('App v{app}', {'app': _appVersion!});
    if (_pcVersion != null) return tr('DroidDeck PC v{pc}', {'pc': _pcVersion!});
    return null;
  }

  List<SavedPc> _pcs = [];

  Future<void> _loadIP() async {
    final prefs = await SharedPreferences.getInstance();
    var pcs = await PcStore.load();
    // PC migrado da versão antiga ainda sem nome: pergunta ao PC em uso.
    final current = pcs.where((p) => p.id == PcStore.currentId).firstOrNull;
    if (current != null && (current.name == 'PC' || current.name == current.ip)) {
      await fetchPcName(current);
      pcs = await PcStore.load();
    }
    if (!mounted) return;
    setState(() {
      _pcs = pcs;
      _ipController.text = prefs.getString(Constants.ipAddrKey) ?? '';
    });
  }

  /// PCs pareados: tocar troca de PC; o menu renomeia ou esquece.
  Widget _buildPcList() {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(tr('PCs pareados'), style: Theme.of(context).textTheme.titleSmall),
        const SizedBox(height: 4),
        for (final pc in _pcs)
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: Icon(pc.id == PcStore.currentId
                ? Icons.radio_button_checked
                : Icons.radio_button_unchecked),
            title: Row(
              children: [
                Expanded(child: Text(pc.name)),
                if (pc.usesHttps)
                  Tooltip(
                    message: tr('HTTPS com certificate pinning'),
                    child: Icon(Icons.lock_outline, size: 16, color: Colors.green.shade400),
                  ),
              ],
            ),
            subtitle: Text(pc.usesHttps ? 'https://${pc.ip}:${pc.httpsPort}' : '${pc.ip}:${pc.port}'),
            onTap: pc.id == PcStore.currentId ? null : () => switchToPc(context, pc),
            trailing: PopupMenuButton<String>(
              onSelected: (v) => v == 'rename' ? _renamePc(pc) : _removePc(pc),
              itemBuilder: (_) => [
                PopupMenuItem(value: 'rename', child: Text(tr('Renomear'))),
                PopupMenuItem(value: 'remove', child: Text(tr('Esquecer este PC'))),
              ],
            ),
          ),
        Text(
          tr('Para acrescentar outro PC, pareie com o QR dele (ou digite o IP abaixo).'),
          style: TextStyle(
              fontSize: 12, color: Theme.of(context).colorScheme.onSurfaceVariant),
        ),
      ],
    );
  }

  Future<void> _renamePc(SavedPc pc) async {
    final ctrl = TextEditingController(text: pc.name);
    final name = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(tr('Nome do PC')),
        content: TextField(controller: ctrl, autofocus: true),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: Text(tr('Cancelar'))),
          FilledButton(
              onPressed: () => Navigator.pop(ctx, ctrl.text.trim()),
              child: Text(tr('Salvar'))),
        ],
      ),
    );
    if (name == null || name.isEmpty) return;
    await PcStore.rename(pc.id, name);
    _loadIP();
  }

  Future<void> _removePc(SavedPc pc) async {
    final wasCurrent = pc.id == PcStore.currentId;
    await PcStore.remove(pc.id);
    final next = await PcStore.current();
    if (!mounted) return;
    if (wasCurrent && next != null) {
      await switchToPc(context, next);
    } else {
      _loadIP();
    }
  }

  Future<void> _findServer() async {
    setState(() => _isLoading = true);
    try {
      final discovery = ServerDiscoveryService();
      final result = await discovery.findServers('255.255.255.255', 5);
      if (result != 'Not Found') {
        _ipController.text = result;
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text(tr('Servidor encontrado: {server}', {'server': result}))),
        );
      } else {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text(tr('Servidor não encontrado'))),
        );
      }
    } catch (e) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(friendlyError(e))),
      );
    } finally {
      setState(() => _isLoading = false);
    }
  }

  Future<void> _saveAndGoBack() async {
    var ip = _ipController.text.trim();
    if (ip.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(tr('Por favor insira um IP válido'))),
      );
      return;
    }

    // Basic Sanitization
    ip = ip.replaceAll('http://', '').replaceAll('https://', '');
    if (ip.endsWith('/')) ip = ip.substring(0, ip.length - 1);

    // Check for port
    String baseUrl;
    String port;
    if (ip.contains(':')) {
      // User provided port
      baseUrl = 'http://$ip';
      port = ip.substring(ip.indexOf(':') + 1);
    } else {
      // Default port
      port = Constants.defaultPort;
      baseUrl = 'http://$ip:$port';
    }

    final prefs = await SharedPreferences.getInstance();
    await prefs.setString(Constants.ipAddrKey, ip); // Save raw IP for UI
    await prefs.setString(Constants.portKey, port); // persiste a porta p/ o splash
    final apiKey = await SecureKeyStore.readCurrentApiKey() ??
        prefs.getString(Constants.apiKeyKey); // mantém a chave do pareamento
    final host = ip.contains(':') ? ip.substring(0, ip.indexOf(':')) : ip;
    final pc = await PcStore.upsert(ip: host, port: port, apiKey: apiKey);
    fetchPcName(pc);

    // Update Singletons immediately
    final effectiveUrl = pc.usesHttps ? pc.baseUrl : baseUrl;
    final client = Injector.get<DroidDeckClient>();
    client.setBaseUrl(effectiveUrl);
    client.setApiKey(apiKey);

    final signalR = Injector.get<SignalRService>();
    await signalR.updateUrl(effectiveUrl, apiKey: apiKey);

    if (mounted) {
      Navigator.of(context).pushReplacementNamed('/home');
    }
  }

  Future<void> _pairWithQr() async {
    final result = await Navigator.of(context).push<String>(
      MaterialPageRoute(builder: (_) => const QrScanPage()),
    );
    if (result == null || !mounted) return;

    final uri = Uri.tryParse(result);
    final ip = uri?.queryParameters['ip'];
    final port = uri?.queryParameters['port'] ?? Constants.defaultPort;
    final qrKey = uri?.queryParameters['key'];
    final qrHttpsPort = uri?.queryParameters['httpsPort'];
    final qrFp = uri?.queryParameters['fp'];

    if (uri == null ||
        uri.scheme != 'droiddeck' ||
        ip == null ||
        ip.isEmpty ||
        qrKey == null ||
        qrKey.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(tr('Esse QR não é de pareamento do DroidDeck. Use o da janela "Parear dispositivo (QR)" do PC.'))),
      );
      return;
    }

    final platformName = switch (defaultTargetPlatform) {
      TargetPlatform.android => 'android',
      TargetPlatform.iOS => 'ios',
      _ => 'mobile',
    };
    final deviceLabel = platformName == 'ios' ? 'iPhone / iPad' : 'Android';

    // 1) Tenta trocar a chave do QR por uma chave individual deste aparelho via HTTPS pinado;
    //    se a porta HTTPS estiver bloqueada no firewall, cai para HTTP sem travar o pareamento.
    var activeKey = qrKey;
    String? pinnedHttpsPort;
    String? pinnedFp;

    Future<bool> tryClaim(String targetBaseUrl, {bool withPin = false}) async {
      if (withPin) {
        PinnedTls.setActivePin(host: ip, fingerprintSha256: qrFp);
      } else {
        PinnedTls.setActivePin();
      }
      try {
        final resp = await Dio(BaseOptions(
          connectTimeout: const Duration(seconds: 3),
          receiveTimeout: const Duration(seconds: 3),
          headers: {'X-API-KEY': qrKey},
        )).post('$targetBaseUrl/api/pairing/claim', data: {
          'name': deviceLabel,
          'platform': platformName,
        });
        if (resp.data is Map && resp.data['key'] is String && (resp.data['key'] as String).isNotEmpty) {
          activeKey = resp.data['key'] as String;
          if (withPin) {
            pinnedHttpsPort = qrHttpsPort;
            pinnedFp = qrFp;
          }
          return true;
        }
      } catch (_) {}
      return false;
    }

    var claimed = false;
    if (qrHttpsPort != null && qrHttpsPort.isNotEmpty && qrFp != null && qrFp.isNotEmpty) {
      claimed = await tryClaim('https://$ip:$qrHttpsPort', withPin: true);
    }
    if (!claimed) {
      await tryClaim('http://$ip:$port', withPin: false);
    }

    // Parear com outro PC acrescenta à lista; o mesmo IP atualiza a chave e o pin TLS.
    final pc = await PcStore.upsert(
      ip: ip,
      port: port,
      apiKey: activeKey,
      httpsPort: pinnedHttpsPort,
      certFingerprint: pinnedFp,
    );
    await fetchPcName(pc);

    final baseUrl = pc.baseUrl;
    final client = Injector.get<DroidDeckClient>();
    client.setBaseUrl(baseUrl);
    client.setApiKey(activeKey);
    final signalR = Injector.get<SignalRService>();
    await signalR.updateUrl(baseUrl, apiKey: activeKey);

    if (mounted) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(tr('Pareado com sucesso!'))),
      );
      Navigator.of(context).pushReplacementNamed('/home');
    }
  }

  Future<void> _openRepo() async {
    final ok = await launchUrl(Uri.parse(Constants.repoUrl),
        mode: LaunchMode.externalApplication);
    if (!ok && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(tr('Não foi possível abrir o navegador.'))),
      );
    }
  }

  Future<void> _checkUpdates() async {
    if (_checkingUpdate) return;
    setState(() => _checkingUpdate = true);
    try {
      final result = await updateService.check(force: true, includeDismissed: true);
      if (!mounted) return;
      if (result.status == UpdateCheckStatus.updateAvailable && result.latestRelease != null) {
        await showAppUpdateDialog(
          context,
          release: result.latestRelease!,
          currentVersion: result.currentVersion,
        );
      } else if (result.status == UpdateCheckStatus.upToDate) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            content: Text(
              tr('Você já está na versão mais recente (v{version}).',
                  {'version': result.currentVersion}),
            ),
          ),
        );
      } else if (result.message != null) {
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(result.message!)));
      }
    } finally {
      if (mounted) setState(() => _checkingUpdate = false);
    }
  }

  /// Deck no navegador: mostra a qual PC está ligado e permite esquecer a chave.
  Widget _buildBrowserPairing() {
    return ListTile(
      contentPadding: EdgeInsets.zero,
      leading: const Icon(Icons.computer),
      // Nome do PC (como no Windows), não o endereço.
      title: FutureBuilder<dynamic>(
        future: Injector.get<DroidDeckClient>().getJson('/api/system/info'),
        builder: (context, snap) {
          final name = (snap.data is Map) ? (snap.data as Map)['name'] as String? : null;
          return Text(name ?? Uri.base.host);
        },
      ),
      subtitle: Text(tr('Este navegador está pareado com o PC.')),
      trailing: TextButton(
        onPressed: () async {
          await (await SharedPreferences.getInstance()).remove(Constants.apiKeyKey);
          if (!mounted) return;
          Navigator.of(context).pushNamedAndRemoveUntil('/', (_) => false);
        },
        child: Text(tr('Esquecer')),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: Text(tr('Configuração')),
      ),
      body: Padding(
        padding: const EdgeInsets.all(16.0),
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
            // No navegador o PC é o próprio endereço da página: sem lista de PCs nem IP.
            if (kIsWeb) _buildBrowserPairing(),
            if (!kIsWeb) ...[
            if (_pcs.isNotEmpty) ...[
              _buildPcList(),
              const Divider(height: 24),
            ],
            Align(
              alignment: Alignment.centerLeft,
              child: TextButton.icon(
                onPressed: () => Navigator.of(context).push(
                  MaterialPageRoute(builder: (_) => const WelcomePage()),
                ),
                icon: const Icon(Icons.help_outline),
                label: Text(tr('Ainda não instalou no PC? Veja como')),
              ),
            ),
            TextField(
              controller: _ipController,
              decoration: InputDecoration(
                labelText: tr('IP do Servidor'),
                hintText: '192.168.x.x',
              ),
            ),
            const SizedBox(height: 16),
            _isLoading
                ? const CircularProgressIndicator()
                : ElevatedButton.icon(
                    onPressed: _findServer,
                    icon: const Icon(Icons.search),
                    label: Text(tr('Pesquisar Servidor')),
                  ),
            const SizedBox(height: 16),
            ElevatedButton.icon(
              onPressed: _pairWithQr,
              icon: const Icon(Icons.qr_code_scanner),
              label: Text(tr('Parear (QR)')),
            ),
            const SizedBox(height: 16),
            ElevatedButton(
              onPressed: _saveAndGoBack,
              child: Text(tr('Salvar')),
            ),
            ],
            const Divider(height: 32),
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: const Icon(Icons.palette_outlined),
              title: Text(tr('Aparência')),
              subtitle: Text(tr('Tema, cores, estilo dos botões, vibração e idioma')),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.of(context).push(
                MaterialPageRoute(builder: (_) => const AppearanceSettingsPage()),
              ),
            ),
            const BackupButtons(),
            if (WebMode.configurator)
              ListTile(
                contentPadding: EdgeInsets.zero,
                leading: const Icon(Icons.devices_outlined),
                title: Text(tr('Dispositivos pareados')),
                subtitle: Text(tr('Gerenciar chaves por aparelho, revogar acessos e ver HTTPS local')),
                trailing: const Icon(Icons.chevron_right),
                onTap: () => Navigator.of(context).push(
                  MaterialPageRoute(builder: (_) => const PairedDevicesPage()),
                ),
              ),
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: const Icon(Icons.extension_outlined),
              title: Text(tr('Integrações')),
              subtitle: Text(tr(
                  'Discord, OBS, Spotify, Twitch, Home Assistant, Hue, Voicemeeter e mais')),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.of(context).push(
                MaterialPageRoute(builder: (_) => const IntegrationsPage()),
              ),
            ),
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: const Icon(Icons.bolt),
              title: Text(tr('Automações')),
              subtitle: Text(tr('Apertar um botão sozinho num horário, quando um app abrir…')),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.of(context).push(
                MaterialPageRoute(builder: (_) => const TriggersPage()),
              ),
            ),
            if (!kIsWeb)
              ListTile(
                contentPadding: EdgeInsets.zero,
                leading: _checkingUpdate
                    ? const SizedBox(
                        width: 22,
                        height: 22,
                        child: CircularProgressIndicator(strokeWidth: 2),
                      )
                    : const Icon(Icons.system_update_outlined),
                title: Text(tr('Verificar atualizações')),
                subtitle: Text(tr('Checa a última versão no GitHub com verificação SHA-256')),
                trailing: const Icon(Icons.chevron_right),
                onTap: _checkingUpdate ? null : _checkUpdates,
              ),
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: const Icon(Icons.star_outline),
              title: Text(tr('DroidDeck no GitHub')),
              subtitle: Text(tr(
                  'Código aberto. Se ele está sendo útil, uma estrela ajuda outras pessoas a encontrar.')),
              trailing: const Icon(Icons.open_in_new),
              onTap: _openRepo,
            ),
            if (_versionFooterText() case final versionText?)
              Padding(
                padding: const EdgeInsets.only(top: 16, bottom: 8),
                child: Text(
                  versionText,
                  textAlign: TextAlign.center,
                  style: TextStyle(
                    fontSize: 12,
                    color: Theme.of(context).colorScheme.onSurfaceVariant,
                  ),
                ),
              ),
          ],
          ),
        ),
      ),
    );
  }

  @override
  void dispose() {
    _ipController.dispose();
    super.dispose();
  }
}
