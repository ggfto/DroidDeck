import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/stream_deck/actions/editors/action_editor.dart';
import 'package:droiddeck/src/stream_deck/buttons/folder_button.dart';
import 'package:flutter/material.dart';

class OpenProfileActionEditor extends StatefulWidget {
  final ActionEditorArgs args;

  const OpenProfileActionEditor({super.key, required this.args});

  @override
  State<OpenProfileActionEditor> createState() => _OpenProfileActionEditorState();
}

class _OpenProfileActionEditorState extends State<OpenProfileActionEditor> {
  late String _source;
  String? _profileId;
  late bool _popup;
  late bool _closeOnTap;
  late String _audioFilter;

  @override
  void initState() {
    super.initState();
    final initial = widget.args.initial;
    _source = folderSourceOf(initial);
    _profileId = initial['profileId'];
    // Perfis antigos com profileId salvo sem "popup" mantêm a abertura em tela cheia;
    // botões novos já nascem com o popup estilo pasta ativado.
    final hasExplicitPopup = initial.containsKey('popup');
    _popup = hasExplicitPopup
        ? initial['popup'] == 'true'
        : (_profileId == null || _profileId!.isEmpty);
    _closeOnTap = initial['closeOnTap'] != 'false';
    _audioFilter = const {'outputs', 'inputs'}.contains(initial['audioFilter'])
        ? initial['audioFilter']!
        : '';
  }

  void _emit() {
    if (_source == 'profile') {
      widget.args.onChanged({
        if (_profileId != null && _profileId!.isNotEmpty) 'profileId': _profileId!,
        if (_popup) 'popup': 'true',
        if (_popup && !_closeOnTap) 'closeOnTap': 'false',
      });
      return;
    }
    widget.args.onChanged({
      'source': _source,
      'popup': 'true',
      if (_source == 'audio' && _audioFilter.isNotEmpty) 'audioFilter': _audioFilter,
    });
  }

  void _selectSource(String next) {
    setState(() {
      _source = next;
      if (next != 'profile') _popup = true;
    });
    _emit();
    final suggested = switch (next) {
      'audio' => tr('Áudio'),
      'media' => tr('Mídia'),
      'webcam' => tr('Câmera'),
      'obs' => 'OBS',
      _ => widget.args.profiles.where((p) => p.id == _profileId).firstOrNull?.name,
    };
    if (suggested != null) widget.args.suggestLabel(suggested);
  }

  @override
  Widget build(BuildContext context) {
    final profiles = widget.args.profiles;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        DropdownButtonFormField<String>(
          initialValue: _source,
          isExpanded: true,
          decoration: InputDecoration(
            labelText: tr('Conteúdo da pasta'),
            border: const OutlineInputBorder(),
          ),
          items: [
            DropdownMenuItem(value: 'profile', child: Text(tr('Pasta de botões (perfil)'))),
            DropdownMenuItem(value: 'audio', child: Text(tr('Áudio e volumes de apps'))),
            DropdownMenuItem(value: 'media', child: Text(tr('Mídia (tocando agora)'))),
            DropdownMenuItem(value: 'webcam', child: Text(tr('Controles da câmera'))),
            DropdownMenuItem(value: 'obs', child: Text(tr('Controles do OBS'))),
          ],
          onChanged: (v) {
            if (v != null) _selectSource(v);
          },
        ),
        if (_source == 'profile') ...[
          const SizedBox(height: 12),
          DropdownButtonFormField<String>(
            initialValue: profiles.any((p) => p.id == _profileId) ? _profileId : null,
            isExpanded: true,
            decoration: InputDecoration(
              labelText: tr('Abrir pasta/perfil'),
              border: const OutlineInputBorder(),
            ),
            items: profiles
                .map((p) => DropdownMenuItem(value: p.id, child: Text(p.name)))
                .toList(),
            onChanged: (val) {
              setState(() => _profileId = val);
              _emit();
              final name = profiles.where((p) => p.id == val).firstOrNull?.name;
              if (name != null) widget.args.suggestLabel(name);
            },
          ),
          const SizedBox(height: 4),
          SwitchListTile(
            contentPadding: EdgeInsets.zero,
            dense: true,
            title: Text(tr('Abrir como popup (estilo pasta)')),
            subtitle: Text(
              tr('Mostra os botões num painel flutuante e exibe a prévia 2×2 no botão.'),
              style: const TextStyle(fontSize: 12),
            ),
            value: _popup,
            onChanged: (v) {
              setState(() => _popup = v);
              _emit();
            },
          ),
          if (_popup)
            SwitchListTile(
              contentPadding: EdgeInsets.zero,
              dense: true,
              title: Text(tr('Fechar popup ao tocar num botão')),
              value: _closeOnTap,
              onChanged: (v) {
                setState(() => _closeOnTap = v);
                _emit();
              },
            ),
        ],
        if (_source == 'audio') ...[
          const SizedBox(height: 12),
          SegmentedButton<String>(
            segments: [
              ButtonSegment(value: '', label: Text(tr('Todos'))),
              ButtonSegment(value: 'outputs', label: Text(tr('Saídas'))),
              ButtonSegment(value: 'inputs', label: Text(tr('Entradas'))),
            ],
            selected: {_audioFilter},
            onSelectionChanged: (v) {
              setState(() => _audioFilter = v.first);
              _emit();
            },
          ),
        ],
        EditorHint(_hintText()),
      ],
    );
  }

  String _hintText() => switch (_source) {
        'audio' => tr(
            'Ao tocar, abre um popup com o volume dos dispositivos e de cada app tocando áudio no PC.'),
        'media' => tr(
            'Ao tocar, abre um popup com o que está tocando agora, botões de mídia e volume dos apps.'),
        'webcam' => tr(
            'Ao tocar, abre um popup para ligar/desligar a câmera, trocar lente e ativar o filtro de privacidade.'),
        'obs' => tr(
            'Ao tocar, abre um popup com cenas do OBS, gravação, live, câmera virtual e replay.'),
        _ => _popup
            ? tr('Ao tocar, abre os botões desse perfil num popup sobre a grade.')
            : tr('Ao tocar, abre esse perfil como uma pasta (use um botão Voltar para retornar).'),
      };
}
