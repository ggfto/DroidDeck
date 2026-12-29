import 'package:droiddeck/core/core.dart';
import 'package:flutter/material.dart';

import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:droiddeck/src/stream_deck/widgets/info_deck_button.dart';

import 'remote_options_field.dart';

/// "Mostrar no botão": monitor do PC ou informação (relógio, clima, comando, URL...),
/// com os campos de cada tipo. Quem chama guarda o tipo e os parâmetros.
class InfoSection extends StatelessWidget {
  final String? type;
  final Map<String, String> params;

  /// Tipo gravado no botão antes da edição (para saber se está travado no celular).
  final String? savedType;

  /// Editando no celular (comando e URL só mudam no configurador do PC).
  final bool remote;

  final void Function(String? type, Map<String, String> params) onChanged;

  const InfoSection({
    super.key,
    required this.type,
    required this.params,
    required this.savedType,
    required this.remote,
    required this.onChanged,
  });

  static const labels = {
    'cpu_monitor': 'Uso da CPU',
    'memory_monitor': 'Uso da memória',
    'gpu_monitor': 'Uso da GPU',
    'network_monitor': 'Rede',
    'system_monitor': 'CPU e memória',
    'disk_monitor': 'Espaço em disco',
    'clock': 'Relógio',
    'time_progress': 'Progresso do tempo',
    'weather': 'Clima',
    'forecast': 'Previsão do tempo',
    'now_playing': 'Tocando agora',
    'command': 'Saída de um comando (PC)',
    'url': 'Valor de uma URL (PC)',
    'volume_slider': 'Controle deslizante (volume, brilho, música)',
    'dial': 'Dial rotativo (volume, brilho, variável)',
    'notifications': 'Notificações do Windows',
    'ai_usage': 'Uso de IA (Claude, Codex, OpenCode, Antigravity, LiteLLM, FreeLLMAPI)',
    'ai_sessions': 'Sessões de IA',
    'website_status': 'Status do site',
    'calendar': 'Calendário',
    'month_calendar': 'Calendário do mês',
    'device_calendar': 'Calendário do celular',
    'notes': 'Notas',
    'checklist': 'Checklist',
    'world_clock': 'Relógio mundial',
    'sun_moon': 'Sol e lua',
    'rss_feed': 'Feed de notícias',
    'top_processes': 'Processos do PC',
    'photo_frame': 'Porta-retrato',
    'webcam': 'Webcam',
    'trackpad': 'Trackpad',
    'dictation': 'Ditado por voz',
    'phone_camera': 'Câmera do celular',
  };

  /// Comando e URL rodam no PC: como os atalhos, só mudam no configurador.
  /// O calendário do mês entra aqui só quando tem endereço (ver _locked).
  static const privileged = {
    'command',
    'url',
    'website_status',
    'calendar',
    'rss_feed',
    'photo_frame',
    'webcam',
    'trackpad',
    'dictation',
    'phone_camera',
  };

  // O calendário do mês é local, mas com endereço ICS quem busca os eventos
  // é o PC — aí ele trava no celular como os demais tipos privilegiados.
  bool get _locked =>
      remote &&
      (privileged.contains(savedType) ||
          (savedType == 'month_calendar' && (params['url']?.trim().isNotEmpty ?? false)));

  String _p(String key, [String fallback = '']) => params[key] ?? fallback;

  void _set(String key, String value) {
    final next = Map.of(params);
    if (value.isEmpty) {
      next.remove(key);
    } else {
      next[key] = value;
    }
    onChanged(type, next);
  }

  @override
  Widget build(BuildContext context) {
    final hint = TextStyle(fontSize: 12, color: Theme.of(context).colorScheme.onSurfaceVariant);
    final options = labels.entries
        .where((e) => !remote || !privileged.contains(e.key) || e.key == type)
        .toList();
    final hasType = type != null && type!.isNotEmpty;
    return Card(
      margin: EdgeInsets.zero,
      child: ExpansionTile(
        initiallyExpanded: hasType,
        shape: const Border(),
        leading: const Icon(Icons.insights_outlined),
        title: Text(tr('Mostrar no botão')),
        subtitle: Text(
          hasType ? (labels[type] != null ? tr(labels[type]!) : type!) : tr('Opcional'),
          style: const TextStyle(fontSize: 12),
        ),
        childrenPadding: const EdgeInsets.fromLTRB(12, 0, 12, 12),
        children: [
          DropdownButtonFormField<String?>(
            initialValue: hasType ? type : null,
            // Sem isto, o botão mede o item mais comprido da lista e estoura
            // a largura do campo no celular (faixa de overflow em debug).
            isExpanded: true,
            decoration: InputDecoration(
              labelText: tr('Informação'),
              border: const OutlineInputBorder(),
            ),
            items: [
              DropdownMenuItem(value: null, child: Text(tr('Nenhuma'))),
              ...options.map((e) => DropdownMenuItem(value: e.key, child: Text(tr(e.value)))),
            ],
            // Trocar o tipo zera os parâmetros do anterior.
            onChanged: _locked ? null : (v) => onChanged(v, v == type ? params : {}),
          ),
          if (_locked)
            Padding(
              padding: const EdgeInsets.only(top: 8),
              child: Text(
                tr('Botões que rodam um comando ou leem uma URL no PC só mudam no '
                    'editor do PC: ícone do DroidDeck na bandeja → "Abrir no navegador".'),
                style: hint,
              ),
            ),
          ..._fields(),
          if (hasType)
            Padding(
              padding: const EdgeInsets.only(top: 12),
              child: Text(tr('O toque continua executando a ação do botão, se houver uma.'),
                  style: hint),
            ),
        ],
      ),
    );
  }

  Widget _note(String text) => Padding(
        padding: const EdgeInsets.only(top: 12),
        child: Text(text, style: const TextStyle(fontSize: 13)),
      );

  Widget _field(String key, String label,
      {String? hint, String? help, bool number = false, int maxLines = 1}) {
    return Padding(
      padding: const EdgeInsets.only(top: 12),
      child: TextFormField(
        key: ValueKey('info_${type}_$key'),
        initialValue: _p(key),
        enabled: !_locked,
        keyboardType: number ? TextInputType.number : null,
        maxLines: maxLines,
        decoration: InputDecoration(
          labelText: label,
          hintText: hint,
          helperText: help,
          helperMaxLines: 3,
          border: const OutlineInputBorder(),
        ),
        onChanged: (v) => _set(key, v.trim()),
      ),
    );
  }

  Widget _switch(String key, String label, bool def, {String on = 'true', String off = 'false'}) {
    return SwitchListTile(
      contentPadding: EdgeInsets.zero,
      dense: true,
      title: Text(label),
      value: _p(key, def ? on : off) == on,
      onChanged: _locked ? null : (v) => _set(key, v ? on : off),
    );
  }

  /// Anel (padrão) ou barra.
  Widget _style() => Padding(
        padding: const EdgeInsets.only(top: 12),
        child: SegmentedButton<String>(
          segments: [
            ButtonSegment(value: 'ring', label: Text(tr('Anel')), icon: const Icon(Icons.donut_large)),
            ButtonSegment(value: 'bars', label: Text(tr('Barra')), icon: const Icon(Icons.align_horizontal_left)),
            ButtonSegment(value: 'chart', label: Text(tr('Gráfico')), icon: const Icon(Icons.show_chart)),
          ],
          selected: {_p('style', 'ring')},
          onSelectionChanged: (v) => _set('style', v.first == 'ring' ? '' : v.first),
        ),
      );

  List<Widget> _fields() {
    switch (type) {
      case 'cpu_monitor':
      case 'memory_monitor':
      case 'gpu_monitor':
        return [_style()];
      case 'system_monitor':
        return [
          _switch('gpu', tr('Mostrar a GPU também'), false),
          _switch('battery', tr('Mostrar a bateria também'), false),
          _switch('net', tr('Mostrar a rede também (download e upload)'), false),
          _note(tr('Uma barra para cada medida; a rede mostra a velocidade numa linha, sem barra. Em botão '
              'alto, a memória mostra quanto está em uso. O que não cabe no botão fica de fora: '
              'aumente a altura em "Tamanho".')),
        ];
      case 'disk_monitor':
        final drive = _p('drive');
        final disks = Injector.get<SignalRService>().systemStats.value.disks;
        return [
          Padding(
            padding: const EdgeInsets.only(top: 12),
            child: DropdownButtonFormField<String>(
              key: ValueKey('disk_drive_$drive'),
              initialValue: drive,
              decoration: InputDecoration(
                labelText: tr('Unidade'),
                border: const OutlineInputBorder(),
              ),
              items: [
                DropdownMenuItem(value: '', child: Text(tr('Todas (uma barra para cada)'))),
                for (final d in disks)
                  DropdownMenuItem(
                    value: d.name,
                    child: Text(d.label.isNotEmpty ? '${d.name} ${d.label}' : d.name),
                  ),
                // Unidade gravada que não aparece agora (HD desligado): continua na lista.
                if (drive.isNotEmpty && !disks.any((d) => d.name == drive))
                  DropdownMenuItem(value: drive, child: Text(drive)),
              ],
              onChanged: (v) => _set('drive', v ?? ''),
            ),
          ),
          if (drive.isNotEmpty) _style(),
          _note(tr('Mostra quanto da unidade está ocupado e quanto ainda está livre. '
              'Atualiza a cada 30 segundos.')),
        ];
      case 'clock':
        final analog = _p('style') == 'analog';
        final showDate = _p('showDate', 'true') != 'false';
        final dateFormat =
            const {'short', 'year', 'long'}.contains(_p('dateFormat')) ? _p('dateFormat') : 'short';
        return [
          Padding(
            padding: const EdgeInsets.only(top: 12),
            child: SegmentedButton<String>(
              segments: [
                ButtonSegment(value: 'digital', label: Text(tr('Digital'))),
                ButtonSegment(value: 'analog', label: Text(tr('Analógico'))),
              ],
              selected: {analog ? 'analog' : 'digital'},
              // Digital é o padrão: não grava nada, como o "Anel" dos medidores.
              onSelectionChanged: (v) => _set('style', v.first == 'analog' ? 'analog' : ''),
            ),
          ),
          if (!analog) _switch('format24', tr('24 horas'), true),
          _switch('showSeconds', tr('Mostrar os segundos'), false),
          _switch('showDate', tr('Mostrar a data'), true),
          if (showDate)
            Padding(
              padding: const EdgeInsets.only(top: 12),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(tr('Formato da data'),
                      style: TextStyle(fontSize: 12, color: Colors.grey[500])),
                  const SizedBox(height: 6),
                  SegmentedButton<String>(
                    segments: [
                      ButtonSegment(value: 'short', label: Text(tr('Curta'))),
                      ButtonSegment(value: 'year', label: Text(tr('Com ano'))),
                      ButtonSegment(value: 'long', label: Text(tr('Por extenso'))),
                    ],
                    selected: {dateFormat},
                    onSelectionChanged: (v) =>
                        _set('dateFormat', v.first == 'short' ? '' : v.first),
                  ),
                ],
              ),
            ),
          if (analog)
            _note(tr('Relógio de ponteiros: o mostrador é de 12 horas, então "24 horas" não se aplica.')),
        ];
      case 'weather':
      case 'forecast':
        return [
          _field('city', tr('Cidade'), hint: 'São Paulo'),
          _switch('units', tr('Em Fahrenheit'), false, on: 'f', off: 'c'),
          if (type == 'forecast')
            _note(tr('Sete dias: dia da semana, ícone do tempo e mínima/máxima. Em botão alto cabem os sete.')),
        ];
      case 'time_progress':
        const periods = ['day', 'week', 'month', 'year'];
        final period = periods.contains(_p('period')) ? _p('period') : 'day';
        return [
          Padding(
            padding: const EdgeInsets.only(top: 12),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(tr('Período'), style: TextStyle(fontSize: 12, color: Colors.grey[500])),
                const SizedBox(height: 6),
                SegmentedButton<String>(
                  segments: [
                    for (final p in periods)
                      ButtonSegment(value: p, label: Text(tr(timePeriodLabel(p)))),
                  ],
                  selected: {period},
                  onSelectionChanged: (v) => _set('period', v.first == 'day' ? '' : v.first),
                ),
              ],
            ),
          ),
        ];
      case 'command':
        return [
          _field('command', tr('Comando'),
              hint: 'powershell -c "(Get-Date).DayOfYear"',
              help: tr('Roda no cmd do PC; o botão mostra a saída (até 10 s).'),
              maxLines: 2),
          _field('format', tr('Formato'),
              hint: '{value}', help: tr('{value} é a saída. Ex.: "Dia {value}"')),
          _field('interval', tr('Atualizar a cada (segundos)'), hint: '60', number: true),
        ];
      case 'url':
        return [
          _field('url', tr('URL'), hint: 'https://api.exemplo.com/status'),
          _field('path', tr('Campo do JSON'),
              hint: 'data.items[0].name', help: tr('Vazio = a resposta inteira.')),
          _field('format', tr('Formato'), hint: '{value}', help: tr('{value} é o valor lido.')),
          _field('interval', tr('Atualizar a cada (segundos)'), hint: '60', number: true),
        ];
      case 'notifications':
        return [
          _field('app', tr('Só do app (opcional)'),
              hint: 'Discord',
              help: tr('Parte do nome como aparece nas notificações do Windows. Vazio = todas.')),
        ];
      case 'ai_usage':
        // Vários provedores no mesmo botão: a lista "providers" manda; o "provider" único é o de perfis antigos.
        const known = ['claude', 'codex', 'opencode', 'agy', 'litellm', 'freellmapi'];
        const names = {
          'claude': 'Claude',
          'codex': 'Codex',
          'opencode': 'OpenCode',
          'agy': 'Antigravity',
          'litellm': 'LiteLLM',
          'freellmapi': 'FreeLLMAPI',
        };
        final saved = (params['providers'] ?? params['provider'] ?? 'claude')
            .split(',')
            .map((e) => e.trim())
            .toList();
        final chosen = known.where(saved.contains).toList();
        final selected = chosen.isEmpty ? ['claude'] : chosen;
        final provider = selected.first;
        final hasChoice = selected.any(
            (p) => p == 'claude' || p == 'codex' || p == 'agy' || p == 'freellmapi');
        // Com um provedor só, OpenCode é tokens; com vários, o modo escolhido vale para os
        // que têm escolha (o PC força o de cada um). O LiteLLM tem a própria escolha abaixo.
        final show = selected.length == 1 && provider == 'opencode'
            ? 'tokens'
            : _p('show', 'plan');
        // Antigravity: grupo de cota no modo Limites do plano (gemini, third_party ou both).
        final agyGroup = const {'gemini', 'third_party', 'both'}.contains(params['agy_group'])
            ? params['agy_group']!
            : 'gemini';
        // LiteLLM: "usage" (só o gasto, padrão) ou "budget" (gasto contra o teto).
        final liteLlmShow = params['litellm_show'] == 'budget' ? 'budget' : 'usage';

        void toggleProvider(String p, bool on) {
          final next = [...selected];
          if (on && !next.contains(p)) next.add(p);
          if (!on) next.remove(p);
          if (next.isEmpty) next.add('claude');
          // Ordem estável = ordem conhecida, não a do clique.
          final ordered = known.where(next.contains).toList();
          onChanged(type, {...params, 'providers': ordered.join(','), 'provider': ordered.first});
        }
        return [
          Padding(
            padding: const EdgeInsets.only(top: 12),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(tr('Ferramenta'), style: TextStyle(fontSize: 12, color: Colors.grey[500])),
                const SizedBox(height: 6),
                Wrap(
                  spacing: 6,
                  runSpacing: 6,
                  children: [
                    for (final p in known)
                      FilterChip(
                        label: Text(names[p]!),
                        selected: selected.contains(p),
                        onSelected: (v) => toggleProvider(p, v),
                      ),
                  ],
                ),
              ],
            ),
          ),
          if (hasChoice)
            Padding(
              padding: const EdgeInsets.only(top: 12),
              child: SegmentedButton<String>(
                segments: [
                  ButtonSegment(value: 'plan', label: Text(tr('Limites do plano'))),
                  ButtonSegment(value: 'tokens', label: Text(tr('Tokens'))),
                ],
                selected: {show},
                onSelectionChanged: (v) => _set('show', v.first),
              ),
            ),
          if (selected.contains('agy') && show != 'tokens')
            Padding(
              padding: const EdgeInsets.only(top: 12),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(tr('Cota do Antigravity'),
                      style: TextStyle(fontSize: 12, color: Colors.grey[500])),
                  const SizedBox(height: 6),
                  SegmentedButton<String>(
                    segments: [
                      const ButtonSegment(value: 'gemini', label: Text('Gemini')),
                      const ButtonSegment(value: 'third_party', label: Text('Claude/GPT')),
                      ButtonSegment(value: 'both', label: Text(tr('Ambos'))),
                    ],
                    selected: {agyGroup},
                    onSelectionChanged: (v) =>
                        _set('agy_group', v.first == 'gemini' ? '' : v.first),
                  ),
                ],
              ),
            ),
          for (final p in selected.where((p) => p == 'litellm' || p == 'freellmapi')) ...[
            if (p == 'litellm')
              Padding(
                padding: const EdgeInsets.only(top: 12),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text(tr('Mostrar do LiteLLM'), style: TextStyle(fontSize: 12, color: Colors.grey[500])),
                    const SizedBox(height: 6),
                    SegmentedButton<String>(
                      segments: [
                        ButtonSegment(value: 'usage', label: Text(tr('Uso'))),
                        ButtonSegment(value: 'budget', label: Text(tr('Orçamento'))),
                      ],
                      selected: {liteLlmShow},
                      onSelectionChanged: (v) => _set('litellm_show', v.first),
                    ),
                  ],
                ),
              ),
            _field('${p}_url', tr('Endereço do gateway'),
                hint: p == 'litellm' ? 'https://llm.exemplo.com' : 'http://localhost:3001',
                help: tr('O padrão é o gateway local; troque pelo endereço do seu.')),
            _GatewayKeyField(key: ValueKey('gwkey_$p'), provider: p, remote: remote),
          ],
          _note(selected.length > 1
              ? tr('Cada ferramenta mostra do seu jeito: o OpenCode só tokens e o LiteLLM o gasto em dólar, no modo escolhido abaixo.')
              : provider == 'litellm'
                  ? liteLlmShow == 'budget'
                      ? tr('Quanto do orçamento em dólar já foi gasto no período, pela chave deste PC.')
                      : tr('Quanto em dólar já foi gasto no período, pela chave deste PC.')
                  : show == 'plan'
                  ? provider == 'freellmapi'
                      ? tr('Tokens e requisições do mês contra o teto mensal das chaves do gateway.')
                      : provider == 'agy'
                          ? tr('Quanto já foi usado da janela de 5 horas e da semana no Antigravity (via agy usage).')
                          : provider == 'codex'
                          ? tr('Quanto já foi usado da janela de 5 horas e da semana, pelo último registro '
                              'do Codex neste PC. Atualiza quando o Codex roda.')
                          : tr('Quanto já foi usado da janela de 5 horas e da semana, como no /usage. Usa '
                              'o login do Claude Code deste PC; nada sai do PC além da consulta à Anthropic.')
              : provider == 'freellmapi'
                  ? tr('Tokens e requisições acumulados no mês, pelo gateway.')
                  : tr('Tokens de hoje e dos últimos 7 dias, somados dos registros que a ferramenta '
                      'guarda no PC (entrada, saída e cache).')),
        ];
      case 'volume_slider':
      case 'dial':
        final isDial = type == 'dial';
        final target = _p('target', 'output');
        // Trocar o alvo limpa os campos do alvo anterior (uma lâmpada não serve ao OBS).
        void setTarget(String? v) => onChanged(type, {'target': v ?? 'output'});
        Widget remote(String key, String label, String url, {String? help}) => RemoteOptionsField(
            url: url, label: label, value: params[key], help: help, onChanged: (v) => _set(key, v));
        return [
          Padding(
            padding: const EdgeInsets.only(top: 12),
            child: DropdownButtonFormField<String>(
              key: ValueKey('slider_target_${type}_$target'),
              initialValue: target,
              isExpanded: true,
              decoration: InputDecoration(
                labelText: tr('Controla'),
                border: const OutlineInputBorder(),
              ),
              items: [
                DropdownMenuItem(value: 'output', child: Text(tr('Som do PC (saída padrão)'))),
                DropdownMenuItem(value: 'input', child: Text(tr('Microfone (entrada padrão)'))),
                DropdownMenuItem(value: 'app', child: Text(tr('Um aplicativo'))),
                DropdownMenuItem(value: 'obs', child: Text(tr('Volume de uma fonte do OBS'))),
                DropdownMenuItem(value: 'discord_user', child: Text(tr('Volume de uma pessoa no Discord'))),
                DropdownMenuItem(value: 'monitor', child: Text(tr('Brilho do monitor'))),
                if (!isDial)
                  DropdownMenuItem(value: 'media', child: Text(tr('Posição da música'))),
                if (isDial)
                  DropdownMenuItem(value: 'variable', child: Text(tr('Variável personalizada'))),
                DropdownMenuItem(value: 'tuya', child: Text(tr('Brilho de lâmpada Smart Life (Tuya)'))),
                DropdownMenuItem(value: 'homeassistant', child: Text(tr('Brilho de luz do Home Assistant'))),
                DropdownMenuItem(value: 'hue', child: Text(tr('Brilho de luz Philips Hue'))),
                DropdownMenuItem(value: 'govee', child: Text(tr('Brilho de luz Govee'))),
                DropdownMenuItem(value: 'keylight', child: Text(tr('Brilho de Elgato Key Light'))),
              ],
              onChanged: setTarget,
            ),
          ),
          if (target == 'variable') ...[
            _field('variable', tr('Nome da variável'), hint: 'placar'),
            _field('step', tr('Passo por giro'), hint: '1', number: true),
            _field('min', tr('Mínimo do arco'), hint: '0', number: true),
            _field('max', tr('Máximo do arco'), hint: '100', number: true),
          ],
          if (target == 'app')
            _field('app', tr('Processo do aplicativo'),
                hint: 'Spotify', help: tr('Nome do processo, sem .exe (Spotify, chrome, Discord).')),
          if (target == 'obs') remote('inputName', tr('Fonte de áudio'), '/api/obs/audio-inputs'),
          if (target == 'discord_user')
            remote('userId', tr('Pessoa'), '/api/slider/options?target=discord_user',
                help: tr('Mostra quem está na call agora. 100% é o volume normal; vai até 200%.')),
          if (target == 'tuya')
            remote('deviceId', tr('Lâmpada'), '/api/slider/options?target=tuya'),
          if (target == 'homeassistant')
            remote('entityId', tr('Luz'),
                '/api/integrations/homeassistant/options/entities?operation=brightness'),
          if (target == 'hue') ...[
            Padding(
              padding: const EdgeInsets.only(top: 12),
              child: SegmentedButton<String>(
                segments: [
                  ButtonSegment(value: 'light', label: Text(tr('Uma luz'))),
                  ButtonSegment(value: 'group', label: Text(tr('Um cômodo'))),
                ],
                selected: {_p('hueTarget', 'light')},
                onSelectionChanged: (v) =>
                    onChanged(type, {'target': 'hue', 'hueTarget': v.first}),
              ),
            ),
            remote('id', _p('hueTarget', 'light') == 'group' ? tr('Cômodo') : tr('Luz'),
                '/api/integrations/hue/options/items?target=${_p('hueTarget', 'light')}'),
          ],
          if (target == 'govee') remote('ip', tr('Luz'), '/api/govee/devices'),
          if (target == 'keylight')
            _field('host', tr('Endereço da Key Light'), hint: '192.168.0.50'),
          if (target == 'monitor') ...[
            remote('monitor', tr('Monitor'), '/api/actions/monitor/list',
                help: tr('Monitor externo precisa do DDC/CI ativado no menu OSD.')),
          ],
          if (target == 'media')
            _note(tr('Arraste para avançar ou voltar na faixa que está tocando no PC.')),
          Padding(
            padding: const EdgeInsets.only(top: 8),
            child: Text(
              isDial
                  ? tr('Arraste para girar o dial; toque no centro para executar a ação do botão.')
                  : tr('Arraste o dedo no botão. Deixe o botão mais largo ou mais alto em "Tamanho" '
                      'para ter mais precisão.'),
              style: TextStyle(fontSize: 12, color: Colors.grey[500]),
            ),
          ),
        ];
      case 'ai_sessions':
        final agent = _p('provider');
        return [
          Padding(
            padding: const EdgeInsets.only(top: 12),
            child: DropdownButtonFormField<String>(
              key: ValueKey('ai_sessions_agent_$agent'),
              initialValue: agent,
              decoration: InputDecoration(
                labelText: tr('Ferramenta'),
                border: const OutlineInputBorder(),
              ),
              items: [
                DropdownMenuItem(value: '', child: Text(tr('Todas as ferramentas'))),
                const DropdownMenuItem(value: 'claude', child: Text('Claude (Claude Code)')),
                const DropdownMenuItem(value: 'codex', child: Text('Codex (OpenAI)')),
                const DropdownMenuItem(value: 'opencode', child: Text('OpenCode')),
                const DropdownMenuItem(value: 'agy', child: Text('Antigravity')),
              ],
              onChanged: (v) => _set('provider', v ?? ''),
            ),
          ),
          _note(tr('Sessões recentes do Claude Code, Codex, OpenCode e Antigravity neste PC (modelo, tokens e última atividade).')),
        ];
      case 'website_status':
        return [
          _field('url', tr('Endereço do site'),
              hint: 'https://exemplo.com',
              help: tr('O PC consulta o endereço a cada minuto.')),
        ];
      case 'calendar':
        return [
          _field('url', tr('Endereço do calendário (ICS)'),
              hint: 'https://.../basic.ics',
              help: tr('Um endereço por linha, se quiser juntar vários calendários: os eventos aparecem misturados, em ordem.'),
              maxLines: 3),
        ];
      case 'month_calendar':
        return [
          _field('url', tr('Endereço do calendário (ICS)'),
              hint: 'https://.../basic.ics',
              help: tr('Opcional. Com um endereço, os dias com eventos ganham um pontinho na grade.'),
              maxLines: 3),
          Padding(
            padding: const EdgeInsets.only(top: 12),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(tr('Primeiro dia da semana'),
                    style: TextStyle(fontSize: 12, color: Colors.grey[500])),
                const SizedBox(height: 6),
                SegmentedButton<String>(
                  segments: [
                    ButtonSegment(value: 'monday', label: Text(tr('Segunda'))),
                    ButtonSegment(value: 'sunday', label: Text(tr('Domingo'))),
                  ],
                  selected: {_p('weekStart') == 'sunday' ? 'sunday' : 'monday'},
                  onSelectionChanged:
                      _locked ? null : (v) => _set('weekStart', v.first == 'sunday' ? 'sunday' : ''),
                ),
              ],
            ),
          ),
          _switch('showOtherMonths', tr('Mostrar dias de outros meses'), true),
          _note(tr('Num botão de 2×2 ou maior, o mês inteiro aparece com hoje destacado. '
              'Num botão menor, aparece o dia de hoje grande. Dê mais casas em "Tamanho" para ver o mês.')),
        ];
      case 'device_calendar':
        return [
          _note(tr('Próximos eventos das agendas sincronizadas neste celular (app de calendário do aparelho). '
              'No Android, o app pede permissão de leitura de calendário na primeira vez. '
              'No navegador, este tipo não está disponível.')),
        ];
      case 'notes':
        return [
          _field('text', tr('Texto'), maxLines: 5),
        ];
      case 'checklist':
        return [
          _field('items', tr('Itens (um por linha)'),
              maxLines: 6,
              help: tr('Comece com [x] os itens já feitos.')),
        ];
      case 'world_clock':
        const knownZones = ['America/Sao_Paulo', 'America/New_York', 'America/Chicago',
          'America/Los_Angeles', 'Europe/London', 'Europe/Lisbon', 'Europe/Paris',
          'Asia/Tokyo', 'Australia/Sydney'];
        final savedZones = (params['zones'] ?? '')
            .split(',')
            .map((e) => e.trim())
            .where((z) => knownZones.contains(z))
            .toList();
        final chosen = savedZones.isEmpty ? ['America/Sao_Paulo', 'America/New_York', 'Europe/London'] : savedZones;
        void toggleZone(String zone, bool on) {
          final next = [...chosen];
          if (on && !next.contains(zone)) next.add(zone);
          if (!on) next.remove(zone);
          if (next.isEmpty) next.add('America/Sao_Paulo');
          final ordered = knownZones.where(next.contains).toList();
          onChanged(type, {...params, 'zones': ordered.join(',')});
        }

        return [
          Padding(
            padding: const EdgeInsets.only(top: 12),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(tr('Cidades'), style: TextStyle(fontSize: 12, color: Colors.grey[500])),
                const SizedBox(height: 6),
                Wrap(
                  spacing: 6,
                  runSpacing: 6,
                  children: [
                    for (final c in worldClockCities)
                      FilterChip(
                        label: Text(tr(c.label)),
                        selected: chosen.contains(c.zone),
                        onSelected: (v) => toggleZone(c.zone, v),
                      ),
                  ],
                ),
              ],
            ),
          ),
        ];
      case 'sun_moon':
        return [
          _field('city', tr('Cidade'), hint: 'São Paulo'),
        ];
      case 'rss_feed':
        return [
          _field('url', tr('Endereço do feed'),
              hint: 'https://exemplo.com/feed.xml',
              help: tr('Feed RSS ou Atom. O PC busca as manchetes.')),
          _field('interval', tr('Atualizar a cada (segundos)'), hint: '900', number: true),
        ];
      case 'top_processes':
        return [
          _note(tr('Os processos que mais usam memória neste PC, atualizados a cada 15 segundos.')),
        ];
      case 'photo_frame':
        return [
          _field('folder', tr('Pasta das fotos'),
              hint: r'C:\Fotos',
              help: tr('Pasta no PC com as fotos (jpg, png, webp).')),
          _field('seconds', tr('Trocar a cada (segundos)'), hint: '30', number: true),
        ];
      case 'webcam':
        return [
          _field('obsSource', tr('Fonte do OBS'),
              hint: 'Webcam',
              help: tr('Se preenchido, o quadro vem desta fonte ou cena do OBS (precisa do OBS aberto e conectado).')),
          _field('url', tr('Endereço da câmera'),
              hint: 'http://192.168.0.10/foto.jpg',
              help: tr('Foto HTTP (instantâneo) ou endereço RTSP (precisa do ffmpeg no PC).'),
              maxLines: 2),
          _field('seconds', tr('Atualizar a cada (segundos)'), hint: '5', number: true),
        ];
      case 'trackpad':
        return [
          _note(tr('Arraste o dedo para mover o mouse do PC. Os botões embaixo são clique esquerdo e direito.')),
        ];
      case 'dictation':
        return [
          _note(tr('Toque no microfone, fale e pare: o texto é digitado no app em foco no PC.')),
        ];
      case 'phone_camera':
        return [
          _note(tr('Toque no ícone para ligar/desligar a transmissão. No OBS, adicione uma fonte de navegador com http://localhost:4787/api/webcam/page.')),
        ];
      case 'now_playing':
        return [
          _switch('tapToggle', tr('Ao tocar, alternar play/pause'), true),
          _note(tr('Com ação de mídia de play/pause (ou nenhuma ação), o toque alterna play/pause.')),
        ];
      default:
        return const [];
    }
  }
}

/// Chave do gateway (LiteLLM/FreeLLMAPI): fica cifrada só no PC, nunca nos parâmetros do
/// botão (o perfil sincroniza com o celular). Salvar e apagar só no configurador do PC.
class _GatewayKeyField extends StatefulWidget {
  final String provider;
  final bool remote;

  const _GatewayKeyField({super.key, required this.provider, required this.remote});

  @override
  State<_GatewayKeyField> createState() => _GatewayKeyFieldState();
}

class _GatewayKeyFieldState extends State<_GatewayKeyField> {
  final _ctrl = TextEditingController();
  bool? _saved;
  bool _busy = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    if (!widget.remote) _load();
  }

  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    try {
      final data =
          await Injector.get<DroidDeckClient>().getJson('/api/ai-usage/key?provider=${widget.provider}');
      if (mounted) setState(() => _saved = data is Map && data['configured'] == true);
    } catch (_) {
      if (mounted) setState(() => _saved = false);
    }
  }

  Future<void> _save() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final data = await Injector.get<DroidDeckClient>().postJson('/api/ai-usage/key', {
        'provider': widget.provider,
        'key': _ctrl.text.trim(),
      });
      _ctrl.clear();
      if (mounted) setState(() => _saved = data is Map && data['configured'] == true);
    } catch (_) {
      if (mounted) setState(() => _error = tr('Não consegui salvar a chave.'));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final hint = TextStyle(fontSize: 12, color: Theme.of(context).colorScheme.onSurfaceVariant);
    if (widget.remote) {
      return Padding(
        padding: const EdgeInsets.only(top: 12),
        child: Text(tr('A chave do gateway só pode ser cadastrada no configurador do PC.'), style: hint),
      );
    }
    return Padding(
      padding: const EdgeInsets.only(top: 12),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          TextFormField(
            controller: _ctrl,
            obscureText: true,
            decoration: InputDecoration(
              labelText: tr('Chave do gateway'),
              hintText: widget.provider == 'litellm' ? 'sk-...' : 'freellmapi-...',
              border: const OutlineInputBorder(),
              helperText: _error ??
                  (_saved == true
                      ? tr('Chave salva neste PC.')
                      : tr('Fica salva só neste PC, cifrada. Salvar vazio apaga a salva.')),
              helperMaxLines: 3,
            ),
          ),
          const SizedBox(height: 8),
          ElevatedButton(
            onPressed: _busy ? null : _save,
            child: Text(tr('Salvar chave neste PC')),
          ),
        ],
      ),
    );
  }
}
