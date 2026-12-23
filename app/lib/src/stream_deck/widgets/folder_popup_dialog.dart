import 'dart:convert';
import 'dart:math' as math;

import 'package:camera/camera.dart';
import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/home/home_controller.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:droiddeck/src/studio/tally_page.dart';
import 'package:flutter/material.dart';

import '../buttons/folder_button.dart';
import 'dynamic_deck_button.dart';
import 'phone_camera_controller.dart';
import 'phone_camera_deck_button.dart';

/// Abre uma pasta flutuante (estilo pasta do Android) por cima da grade do deck.
/// Suporta perfis/pastas de botões e pastas dinâmicas (Áudio/apps, Mídia, Câmera e OBS).
Future<void> showFolderPopup({
  required BuildContext context,
  required DeckButton triggerButton,
  required List<DeckProfile> profiles,
  required void Function(DeckButton button) onPressButton,
  void Function(DeckProfile profile)? onOpenFullscreen,
}) {
  final params = triggerButton.action?.parameters ?? const <String, String>{};
  final source = folderSourceOf(params);
  final closeOnTap = params['closeOnTap'] != 'false';

  DeckProfile? targetProfile;
  if (source == 'profile') {
    final targetId = params['profileId'];
    if (targetId != null && targetId.isNotEmpty) {
      targetProfile = profiles.where((p) => p.id == targetId).firstOrNull;
    }
  }

  final title = (triggerButton.label?.trim().isNotEmpty ?? false)
      ? triggerButton.label!.trim()
      : switch (source) {
          'audio' => tr('Áudio'),
          'media' => tr('Mídia'),
          'webcam' => tr('Câmera'),
          'obs' => 'OBS',
          _ => targetProfile?.name ?? tr('Pasta'),
        };

  return showGeneralDialog<void>(
    context: context,
    barrierDismissible: true,
    barrierLabel: tr('Fechar'),
    barrierColor: Colors.black.withValues(alpha: 0.62),
    transitionDuration: const Duration(milliseconds: 180),
    transitionBuilder: (ctx, anim, _, child) {
      final curved = CurvedAnimation(parent: anim, curve: Curves.easeOutCubic);
      return FadeTransition(
        opacity: curved,
        child: ScaleTransition(
          scale: Tween<double>(begin: 0.90, end: 1.0).animate(curved),
          child: child,
        ),
      );
    },
    pageBuilder: (dialogCtx, _, __) {
      return DeckProfilesScope(
        profiles: profiles,
        child: _FolderPopupShell(
          title: title,
          source: source,
          params: params,
          targetProfile: targetProfile,
          closeOnTap: closeOnTap,
          onPressButton: (btn) {
            final nestedPopup = isPopupFolderAction(btn.action);
            if (closeOnTap && !nestedPopup && Navigator.of(dialogCtx).canPop()) {
              Navigator.of(dialogCtx).pop();
            }
            onPressButton(btn);
          },
          onOpenFullscreen: targetProfile == null || onOpenFullscreen == null
              ? null
              : () {
                  Navigator.of(dialogCtx).pop();
                  onOpenFullscreen(targetProfile!);
                },
        ),
      );
    },
  );
}

class _FolderPopupShell extends StatelessWidget {
  final String title;
  final String source;
  final Map<String, String> params;
  final DeckProfile? targetProfile;
  final bool closeOnTap;
  final void Function(DeckButton button) onPressButton;
  final VoidCallback? onOpenFullscreen;

  const _FolderPopupShell({
    required this.title,
    required this.source,
    required this.params,
    required this.targetProfile,
    required this.closeOnTap,
    required this.onPressButton,
    this.onOpenFullscreen,
  });

  @override
  Widget build(BuildContext context) {
    final media = MediaQuery.sizeOf(context);
    final maxW = math.min(media.width - 32, media.width > 700 ? 520.0 : 420.0);
    final maxH = media.height * 0.78;
    final scheme = Theme.of(context).colorScheme;

    return SafeArea(
      child: Center(
        child: Material(
          color: scheme.surfaceContainerHigh,
          elevation: 16,
          shadowColor: Colors.black54,
          borderRadius: BorderRadius.circular(24),
          clipBehavior: Clip.antiAlias,
          child: ConstrainedBox(
            constraints: BoxConstraints(maxWidth: maxW, maxHeight: maxH, minWidth: 260),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(18, 12, 8, 8),
                  child: Row(
                    children: [
                      Icon(_headerIcon(), size: 20, color: scheme.primary),
                      const SizedBox(width: 10),
                      Expanded(
                        child: Text(
                          title,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: Theme.of(context)
                              .textTheme
                              .titleMedium
                              ?.copyWith(fontWeight: FontWeight.w700),
                        ),
                      ),
                      if (onOpenFullscreen != null)
                        IconButton(
                          icon: const Icon(Icons.open_in_full, size: 18),
                          tooltip: tr('Abrir pasta em tela cheia'),
                          onPressed: onOpenFullscreen,
                        ),
                      IconButton(
                        icon: const Icon(Icons.close, size: 20),
                        tooltip: tr('Fechar'),
                        onPressed: () => Navigator.of(context).pop(),
                      ),
                    ],
                  ),
                ),
                const Divider(height: 1),
                Flexible(
                  child: switch (source) {
                    'audio' => _AudioFolderBody(filter: params['audioFilter'] ?? ''),
                    'media' => const _MediaFolderBody(),
                    'webcam' => const _WebcamFolderBody(),
                    'obs' => const _ObsFolderBody(),
                    _ => _ProfileFolderBody(
                        profile: targetProfile,
                        onPressButton: onPressButton,
                      ),
                  },
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  IconData _headerIcon() => switch (source) {
        'audio' => Icons.tune,
        'media' => Icons.music_note,
        'webcam' => Icons.videocam,
        'obs' => Icons.movie_outlined,
        _ => Icons.folder_open,
      };
}

// ---- 1. Pasta de botões (perfil existente) ----

class _ProfileFolderBody extends StatelessWidget {
  final DeckProfile? profile;
  final void Function(DeckButton button) onPressButton;

  const _ProfileFolderBody({
    required this.profile,
    required this.onPressButton,
  });

  @override
  Widget build(BuildContext context) {
    final p = profile;
    if (p == null) {
      return Padding(
        padding: const EdgeInsets.all(24),
        child: Text(
          tr('Nenhuma pasta selecionada. Edite este botão para escolher um perfil.'),
          textAlign: TextAlign.center,
        ),
      );
    }
    final buttons = [...p.buttons]
      ..sort((a, b) {
        final r = a.row.compareTo(b.row);
        return r != 0 ? r : a.column.compareTo(b.column);
      });
    if (buttons.isEmpty) {
      return Padding(
        padding: const EdgeInsets.all(24),
        child: Text(
          tr('Esta pasta ainda não tem botões.'),
          textAlign: TextAlign.center,
        ),
      );
    }

    return LayoutBuilder(builder: (context, c) {
      final cols = c.maxWidth >= 420 ? 4 : 3;
      return GridView.builder(
        shrinkWrap: true,
        padding: const EdgeInsets.all(14),
        gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
          crossAxisCount: cols,
          mainAxisSpacing: 10,
          crossAxisSpacing: 10,
          childAspectRatio: 1,
        ),
        itemCount: buttons.length,
        itemBuilder: (context, index) {
          final b = buttons[index];
          return DynamicDeckButton(
            button: b,
            liveKeys: !WebMode.configurator,
            onTap: () => onPressButton(b),
            onLongPress: () => onPressButton(b),
          );
        },
      );
    });
  }
}

// ---- 2. Pasta de áudio e volumes de apps ----

class _AudioFolderBody extends StatefulWidget {
  final String filter; // '' | 'outputs' | 'inputs'

  const _AudioFolderBody({required this.filter});

  @override
  State<_AudioFolderBody> createState() => _AudioFolderBodyState();
}

class _AudioFolderBodyState extends State<_AudioFolderBody> {
  late final HomeController _mixer;
  late String _tab;

  @override
  void initState() {
    super.initState();
    _tab = widget.filter == 'inputs' ? 'inputs' : 'outputs';
    _mixer = HomeController();
    _refresh();
  }

  Future<void> _refresh() async {
    await Future.wait([
      _mixer.fetchOutputs(),
      _mixer.fetchInputs(),
    ]);
  }

  @override
  void dispose() {
    _mixer.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final showSwitcher = widget.filter.isEmpty;
    return Watch((context) {
      final loading = _mixer.isLoading.value &&
          _mixer.outputs.value.isEmpty &&
          _mixer.inputs.value.isEmpty;
      final isInput = _tab == 'inputs';
      final devices = isInput ? _mixer.inputs.value : _mixer.outputs.value;

      return Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (showSwitcher)
            Padding(
              padding: const EdgeInsets.fromLTRB(14, 10, 10, 4),
              child: Row(
                children: [
                  Expanded(
                    child: SegmentedButton<String>(
                      segments: [
                        ButtonSegment(
                          value: 'outputs',
                          icon: const Icon(Icons.volume_up, size: 16),
                          label: Text(tr('Saídas')),
                        ),
                        ButtonSegment(
                          value: 'inputs',
                          icon: const Icon(Icons.mic, size: 16),
                          label: Text(tr('Entradas')),
                        ),
                      ],
                      selected: {_tab},
                      onSelectionChanged: (v) => setState(() => _tab = v.first),
                    ),
                  ),
                  IconButton(
                    icon: const Icon(Icons.refresh, size: 18),
                    tooltip: tr('Atualizar'),
                    onPressed: _refresh,
                  ),
                ],
              ),
            ),
          if (loading)
            const Padding(
              padding: EdgeInsets.all(28),
              child: CircularProgressIndicator(),
            )
          else if (devices.isEmpty)
            Padding(
              padding: const EdgeInsets.all(24),
              child: Text(
                isInput
                    ? tr('Nenhum dispositivo de entrada encontrado.')
                    : tr('Nenhum dispositivo de saída encontrado.'),
                textAlign: TextAlign.center,
              ),
            )
          else
            Flexible(
              child: ListView.separated(
                shrinkWrap: true,
                padding: const EdgeInsets.fromLTRB(12, 8, 12, 14),
                itemCount: devices.length,
                separatorBuilder: (_, __) => const SizedBox(height: 8),
                itemBuilder: (context, i) => _CompactMixerCard(
                  item: devices[i],
                  controller: _mixer,
                  isInput: isInput,
                ),
              ),
            ),
        ],
      );
    });
  }
}

class _CompactMixerCard extends StatelessWidget {
  final MixerEntity item;
  final HomeController controller;
  final bool isInput;

  const _CompactMixerCard({
    required this.item,
    required this.controller,
    required this.isInput,
  });

  @override
  Widget build(BuildContext context) {
    final device = item.device;
    final channels = device.channels ?? const [];
    final scheme = Theme.of(context).colorScheme;

    return Container(
      padding: const EdgeInsets.fromLTRB(12, 10, 12, 8),
      decoration: BoxDecoration(
        color: scheme.surfaceContainerHighest.withValues(alpha: 0.55),
        borderRadius: BorderRadius.circular(14),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          VolumeControl(
            label: device.title ?? item.id ?? tr('Desconhecido'),
            volume: device.volume,
            isMuted: device.mute,
            iconBase64: device.icon,
            onVolumeChanged: (val) => controller.setVolume(item.id!, val),
            onMuteToggle: () => controller.toggleMute(item.id!, device.mute),
          ),
          if (channels.isNotEmpty) ...[
            const Divider(height: 12),
            for (final ch in channels)
              Padding(
                padding: const EdgeInsets.only(left: 10),
                child: VolumeControl(
                  label: ch.description ?? 'App ${ch.id}',
                  volume: ch.volume,
                  isMuted: ch.mute,
                  iconBase64: ch.icon,
                  onVolumeChanged: (val) =>
                      controller.setChannelVolume(item.id!, ch.id, val),
                  onMuteToggle: () =>
                      controller.toggleChannelMute(item.id!, ch.id, ch.mute),
                ),
              ),
          ],
        ],
      ),
    );
  }
}

// ---- 3. Pasta de mídia (tocando agora + controles + volumes de apps) ----

class _MediaFolderBody extends StatefulWidget {
  const _MediaFolderBody();

  @override
  State<_MediaFolderBody> createState() => _MediaFolderBodyState();
}

class _MediaFolderBodyState extends State<_MediaFolderBody> {
  late final HomeController _mixer;

  @override
  void initState() {
    super.initState();
    _mixer = HomeController();
    _mixer.fetchOutputs();
  }

  @override
  void dispose() {
    _mixer.dispose();
    super.dispose();
  }

  Future<void> _sendMedia(String cmd) async {
    try {
      await Injector.get<DroidDeckClient>()
          .postJson('/api/v1/Media/command', {'command': cmd});
    } catch (_) {}
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Watch((context) {
      final sr = Injector.get<SignalRService>();
      final np = sr.stateOf('ReceiveNowPlaying');
      final title = np['title'] as String?;
      final artist = np['artist'] as String?;
      final playing = np['playing'] == true || sr.mediaPlaying.value;
      var thumb = np['thumbnailBase64'] as String?;
      if (thumb != null && thumb.startsWith('data:')) {
        thumb = thumb.substring(thumb.indexOf(',') + 1);
      }
      Widget? cover;
      if (thumb != null && thumb.isNotEmpty) {
        try {
          cover = ClipRRect(
            borderRadius: BorderRadius.circular(10),
            child: Image.memory(
              base64Decode(thumb),
              width: 56,
              height: 56,
              fit: BoxFit.cover,
              gaplessPlayback: true,
              errorBuilder: (_, __, ___) => const Icon(Icons.music_note, size: 32),
            ),
          );
        } catch (_) {}
      }

      final outputs = _mixer.outputs.value;
      final primary = outputs.isNotEmpty ? outputs.first : null;

      return SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(14, 12, 14, 14),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Container(
              padding: const EdgeInsets.all(12),
              decoration: BoxDecoration(
                color: scheme.surfaceContainerHighest.withValues(alpha: 0.55),
                borderRadius: BorderRadius.circular(16),
              ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Row(
                    children: [
                      cover ??
                          Container(
                            width: 56,
                            height: 56,
                            decoration: BoxDecoration(
                              color: scheme.primaryContainer,
                              borderRadius: BorderRadius.circular(10),
                            ),
                            child: Icon(Icons.music_note, color: scheme.onPrimaryContainer),
                          ),
                      const SizedBox(width: 12),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              (title != null && title.isNotEmpty) ? title : tr('Nada tocando'),
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 14),
                            ),
                            if (artist != null && artist.isNotEmpty)
                              Text(
                                artist,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: TextStyle(fontSize: 12, color: scheme.onSurfaceVariant),
                              ),
                          ],
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 12),
                  Row(
                    mainAxisAlignment: MainAxisAlignment.spaceEvenly,
                    children: [
                      IconButton.filledTonal(
                        icon: const Icon(Icons.skip_previous),
                        tooltip: tr('Anterior'),
                        onPressed: () => _sendMedia('previous'),
                      ),
                      IconButton.filled(
                        iconSize: 28,
                        icon: Icon(playing ? Icons.pause : Icons.play_arrow),
                        tooltip: 'Play/Pause',
                        onPressed: () => _sendMedia('playpause'),
                      ),
                      IconButton.filledTonal(
                        icon: const Icon(Icons.skip_next),
                        tooltip: tr('Próxima'),
                        onPressed: () => _sendMedia('next'),
                      ),
                      IconButton.filledTonal(
                        icon: const Icon(Icons.stop),
                        tooltip: tr('Parar'),
                        onPressed: () => _sendMedia('stop'),
                      ),
                    ],
                  ),
                ],
              ),
            ),
            if (primary != null) ...[
              const SizedBox(height: 10),
              _CompactMixerCard(item: primary, controller: _mixer, isInput: false),
            ],
          ],
        ),
      );
    });
  }
}

// ---- 4. Pasta da câmera / webcam ----

class _WebcamFolderBody extends StatefulWidget {
  const _WebcamFolderBody();

  @override
  State<_WebcamFolderBody> createState() => _WebcamFolderBodyState();
}

class _WebcamFolderBodyState extends State<_WebcamFolderBody> {
  Map<String, dynamic>? _virtualCam;

  @override
  void initState() {
    super.initState();
    PhoneCameraController.instance.syncServerPrivacy();
    _loadVirtualCamStatus();
  }

  Future<void> _loadVirtualCamStatus() async {
    try {
      final data = await Injector.get<DroidDeckClient>().getJson('/api/webcam/virtual-camera');
      if (mounted && data is Map) {
        setState(() => _virtualCam = Map<String, dynamic>.from(data));
      }
    } catch (_) {}
  }

  @override
  Widget build(BuildContext context) {
    final ctrl = PhoneCameraController.instance;
    final scheme = Theme.of(context).colorScheme;

    return Watch((context) {
      ctrl.syncServerPrivacy();
      final isOn = ctrl.on.value;
      final paused = ctrl.privacy.value;
      final fps = ctrl.fps.value;
      final err = ctrl.error.value;
      final camCount = ctrl.cameraCount.value;
      ctrl.revision.value;
      final cam = ctrl.camera;
      final previewing = isOn && cam != null && cam.value.isInitialized;
      final vcamActive = _virtualCam?['active'] == true;
      final vcamInstalled = _virtualCam?['installed'] == true;

      return SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(14, 12, 14, 14),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            AspectRatio(
              aspectRatio: 16 / 9,
              child: ClipRRect(
                borderRadius: BorderRadius.circular(14),
                child: Stack(
                  fit: StackFit.expand,
                  children: [
                    if (previewing)
                      paused ? const PhoneCameraPrivacyShield() : CameraPreview(cam)
                    else
                      Container(
                        color: scheme.surfaceContainerHighest,
                        alignment: Alignment.center,
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Icon(Icons.videocam_off_outlined,
                                size: 36, color: scheme.onSurfaceVariant),
                            const SizedBox(height: 6),
                            Text(
                              err ?? tr('Câmera desligada'),
                              textAlign: TextAlign.center,
                              style: TextStyle(fontSize: 12, color: scheme.onSurfaceVariant),
                            ),
                          ],
                        ),
                      ),
                    if (previewing && !paused && fps > 0)
                      Positioned(
                        top: 8,
                        left: 8,
                        child: Container(
                          padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 3),
                          decoration: BoxDecoration(
                            color: Colors.black.withValues(alpha: 0.6),
                            borderRadius: BorderRadius.circular(6),
                          ),
                          child: Text(
                            '$fps fps',
                            style: const TextStyle(
                                color: Colors.white, fontSize: 11, fontWeight: FontWeight.w600),
                          ),
                        ),
                      ),
                    if (_virtualCam != null)
                      Positioned(
                        top: 8,
                        right: 8,
                        child: Container(
                          padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 3),
                          decoration: BoxDecoration(
                            color: vcamActive
                                ? Colors.green.withValues(alpha: 0.85)
                                : Colors.black.withValues(alpha: 0.6),
                            borderRadius: BorderRadius.circular(6),
                          ),
                          child: Text(
                            vcamActive
                                ? 'DroidDeck Camera'
                                : (vcamInstalled
                                    ? tr('Câmera virtual pronta')
                                    : tr('Câmera virtual inativa')),
                            style: const TextStyle(
                                color: Colors.white, fontSize: 10.5, fontWeight: FontWeight.w600),
                          ),
                        ),
                      ),
                  ],
                ),
              ),
            ),
            const SizedBox(height: 12),
            Row(
              children: [
                Expanded(
                  child: _PopupActionTile(
                    icon: isOn ? Icons.videocam_off : Icons.videocam,
                    label: isOn ? tr('Desligar') : tr('Ligar câmera'),
                    active: isOn,
                    activeColor: Colors.redAccent,
                    onTap: WebMode.configurator ? null : () => ctrl.toggle(),
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: _PopupActionTile(
                    icon: Icons.cameraswitch_outlined,
                    label: tr('Trocar câmera'),
                    onTap: (!WebMode.configurator && isOn && camCount > 1)
                        ? () => ctrl.switchCamera()
                        : null,
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: _PopupActionTile(
                    icon: paused ? Icons.visibility_off : Icons.visibility,
                    label: paused ? tr('Retomar câmera') : tr('Privacidade'),
                    active: paused,
                    activeColor: const Color(0xFFF5B301),
                    activeForeground: const Color(0xFF141820),
                    onTap: () => ctrl.togglePrivacy(),
                  ),
                ),
              ],
            ),
          ],
        ),
      );
    });
  }
}

// ---- 5. Pasta do OBS (cenas + gravar/live/câmera virtual/replay) ----

class _ObsFolderBody extends StatefulWidget {
  const _ObsFolderBody();

  @override
  State<_ObsFolderBody> createState() => _ObsFolderBodyState();
}

class _ObsFolderBodyState extends State<_ObsFolderBody> {
  List<String> _scenes = const [];
  bool _loading = false;
  bool _connecting = false;

  @override
  void initState() {
    super.initState();
    _loadScenes();
  }

  Future<void> _loadScenes() async {
    setState(() => _loading = true);
    try {
      final data = await Injector.get<DroidDeckClient>().getJson('/api/obs/scenes');
      if (mounted && data is List) {
        setState(() => _scenes = data.map((e) => '$e').where((s) => s.isNotEmpty).toList());
      }
    } catch (_) {
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  Future<void> _connect() async {
    setState(() => _connecting = true);
    try {
      await Injector.get<DroidDeckClient>().postJson('/api/obs/connect');
      await _loadScenes();
    } catch (_) {
    } finally {
      if (mounted) setState(() => _connecting = false);
    }
  }

  Future<void> _obsAction(String op, [Map<String, String> extra = const {}]) async {
    try {
      await Injector.get<DroidDeckClient>().executeAction(
        DeckAction(type: 'obs', parameters: {'operation': op, ...extra}),
      );
    } catch (_) {}
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Watch((context) {
      final obs = Injector.get<SignalRService>().obsState.value;
      final connected = obs['connected'] == true;
      final recording = obs['recording'] == true;
      final paused = obs['recordPaused'] == true;
      final streaming = obs['streaming'] == true;
      final virtualCam = obs['virtualCam'] == true;
      final replayBuffer = obs['replayBuffer'] == true;
      final currentScene = obs['currentScene'] as String?;
      final previewScene = obs['previewScene'] as String?;

      if (!connected) {
        return Padding(
          padding: const EdgeInsets.all(24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(Icons.videocam_off_outlined, size: 36, color: scheme.onSurfaceVariant),
              const SizedBox(height: 8),
              Text(tr('OBS desconectado.'), textAlign: TextAlign.center),
              const SizedBox(height: 12),
              FilledButton.icon(
                onPressed: _connecting ? null : _connect,
                icon: const Icon(Icons.link),
                label: Text(_connecting ? tr('Conectando…') : tr('Conectar ao OBS')),
              ),
            ],
          ),
        );
      }

      return SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(14, 12, 14, 14),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(
                  child: _PopupActionTile(
                    icon: Icons.fiber_manual_record,
                    label: recording ? tr('Gravando') : tr('Gravar'),
                    active: recording,
                    activeColor: Colors.redAccent,
                    onTap: () => _obsAction('toggleRecord'),
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: _PopupActionTile(
                    icon: paused ? Icons.play_arrow : Icons.pause,
                    label: paused ? tr('Retomar') : tr('Pausar gravação'),
                    active: paused,
                    activeColor: Colors.orangeAccent,
                    onTap: recording ? () => _obsAction('toggleRecordPause') : null,
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: _PopupActionTile(
                    icon: Icons.sensors,
                    label: streaming ? tr('No ar') : 'Live',
                    active: streaming,
                    activeColor: Colors.redAccent,
                    onTap: () => _obsAction('toggleStream'),
                  ),
                ),
              ],
            ),
            const SizedBox(height: 8),
            Row(
              children: [
                Expanded(
                  child: _PopupActionTile(
                    icon: Icons.videocam,
                    label: tr('Câmera virtual'),
                    active: virtualCam,
                    activeColor: scheme.primary,
                    onTap: () => _obsAction('toggleVirtualCam'),
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: _PopupActionTile(
                    icon: Icons.history,
                    label: 'Replay buffer',
                    active: replayBuffer,
                    activeColor: scheme.primary,
                    onTap: () => _obsAction('toggleReplayBuffer'),
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: _PopupActionTile(
                    icon: Icons.save_alt,
                    label: tr('Salvar replay'),
                    onTap: replayBuffer ? () => _obsAction('saveReplay') : null,
                  ),
                ),
              ],
            ),
            const SizedBox(height: 14),
            Row(
              children: [
                Text(
                  tr('Cenas'),
                  style: TextStyle(
                    fontSize: 12,
                    fontWeight: FontWeight.w600,
                    color: scheme.onSurfaceVariant,
                  ),
                ),
                const Spacer(),
                IconButton(
                  icon: const Icon(Icons.refresh, size: 16),
                  visualDensity: VisualDensity.compact,
                  onPressed: _loading ? null : _loadScenes,
                ),
              ],
            ),
            if (_loading && _scenes.isEmpty)
              const Padding(
                padding: EdgeInsets.all(16),
                child: Center(child: CircularProgressIndicator(strokeWidth: 2)),
              )
            else if (_scenes.isEmpty)
              Text(tr('Nenhuma cena encontrada.'),
                  style: TextStyle(fontSize: 12, color: scheme.onSurfaceVariant))
            else
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  for (final scene in _scenes)
                    ChoiceChip(
                      label: Text(scene),
                      selected: scene == currentScene || scene == previewScene,
                      selectedColor: scene == currentScene
                          ? tallyProgramColor.withValues(alpha: 0.85)
                          : tallyPreviewColor.withValues(alpha: 0.85),
                      labelStyle: (scene == currentScene || scene == previewScene)
                          ? const TextStyle(color: Colors.white, fontWeight: FontWeight.w600)
                          : null,
                      onSelected: (_) => _obsAction('setScene', {'scene': scene}),
                    ),
                ],
              ),
          ],
        ),
      );
    });
  }
}

class _PopupActionTile extends StatelessWidget {
  final IconData icon;
  final String label;
  final bool active;
  final Color? activeColor;
  final Color? activeForeground;
  final VoidCallback? onTap;

  const _PopupActionTile({
    required this.icon,
    required this.label,
    this.active = false,
    this.activeColor,
    this.activeForeground,
    this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final enabled = onTap != null;
    final bg = active
        ? (activeColor ?? scheme.primary)
        : scheme.surfaceContainerHighest.withValues(alpha: enabled ? 0.75 : 0.35);
    final fg = active
        ? (activeForeground ?? Colors.white)
        : scheme.onSurface.withValues(alpha: enabled ? 0.9 : 0.38);

    return Material(
      color: bg,
      borderRadius: BorderRadius.circular(14),
      child: InkWell(
        borderRadius: BorderRadius.circular(14),
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 12),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(icon, size: 22, color: fg),
              const SizedBox(height: 5),
              Text(
                label,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                textAlign: TextAlign.center,
                style: TextStyle(fontSize: 11, fontWeight: FontWeight.w600, color: fg),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
