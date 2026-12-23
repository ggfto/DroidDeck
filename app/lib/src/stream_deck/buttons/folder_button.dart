import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/material.dart';

import '../actions/action_catalog.dart';
import '../widgets/phone_camera_controller.dart';
import 'button_icons.dart';
import 'button_look.dart';
import 'colors.dart';

/// Fontes suportadas por uma ação `open_profile` (pasta tradicional ou pasta popup).
String folderSourceOf(Map<String, String> params) => switch (params['source']) {
      'audio' => 'audio',
      'media' => 'media',
      'webcam' => 'webcam',
      'obs' => 'obs',
      _ => 'profile',
    };

/// Verdadeiro quando o toque em `open_profile` deve abrir o popup flutuante (estilo
/// pasta do Android) em vez de trocar o deck inteiro de página.
bool isPopupFolderAction(DeckAction? action) {
  if (action == null || action.type != 'open_profile') return false;
  final source = folderSourceOf(action.parameters);
  return source != 'profile' || action.parameters['popup'] == 'true';
}

/// Disponibiliza a lista de perfis do deck na árvore para que o renderer de pasta
/// desenhe a miniatura 2×2 dos botões dentro do perfil alvo.
class DeckProfilesScope extends InheritedWidget {
  final List<DeckProfile> profiles;

  const DeckProfilesScope({
    super.key,
    required this.profiles,
    required super.child,
  });

  static List<DeckProfile> maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<DeckProfilesScope>()?.profiles ?? const [];

  @override
  bool updateShouldNotify(DeckProfilesScope oldWidget) => !identical(profiles, oldWidget.profiles);
}

/// Visual da ação `open_profile`:
/// - Pasta popup de perfil: miniatura 2×2 dos 4 primeiros botões (estilo pasta do Android).
/// - Pastas inteligentes (Áudio, Mídia, Câmera, OBS): grade 2×2 temática com estado ao vivo.
/// - Pasta clássica (tela cheia): ícone padrão de pasta.
class FolderButtonRenderer extends ButtonRenderer {
  const FolderButtonRenderer();

  @override
  Widget build(ButtonLook look) {
    final source = folderSourceOf(look.params);
    final isPopup = isPopupFolderAction(look.action);

    bool active = false;
    Color? activeColor;
    if (source == 'webcam') {
      final cam = PhoneCameraController.instance;
      cam.syncServerPrivacy();
      final isOn = cam.on.value;
      final paused = cam.privacy.value;
      active = isOn || paused;
      activeColor = paused ? const Color(0xFFF5B301) : Colors.redAccent;
    } else if (source == 'obs') {
      try {
        final obs = Injector.get<SignalRService>().obsState.value;
        active = obs['recording'] == true || obs['streaming'] == true;
        activeColor = Colors.redAccent;
      } catch (_) {}
    }

    if (!isPopup) {
      return look.tile(
        active: active,
        activeColor: activeColor,
        icon: look.icon(fallback: Icons.folder),
        label: look.ownLabel,
      );
    }

    final defaultLabel = switch (source) {
      'audio' => tr('Áudio'),
      'media' => tr('Mídia'),
      'webcam' => tr('Câmera'),
      'obs' => 'OBS',
      _ => null,
    };

    return Builder(builder: (context) {
      String? resolvedLabel = look.ownLabel ?? defaultLabel;
      DeckProfile? target;
      if (source == 'profile') {
        final targetId = look.params['profileId'];
        if (targetId != null && targetId.isNotEmpty) {
          for (final p in DeckProfilesScope.maybeOf(context)) {
            if (p.id == targetId) {
              target = p;
              break;
            }
          }
        }
        resolvedLabel ??= target?.name ?? tr('Pasta');
      }

      final iconWidget = look.hasOwnIcon
          ? look.icon()
          : _FolderPreviewBadge(source: source, targetProfile: target);

      return look.tile(
        active: active,
        activeColor: activeColor,
        icon: iconWidget,
        label: resolvedLabel,
      );
    });
  }
}

/// Miniatura 2×2 estilo pasta do Android para o botão fechado na grade.
class _FolderPreviewBadge extends StatelessWidget {
  final String source;
  final DeckProfile? targetProfile;

  const _FolderPreviewBadge({
    required this.source,
    required this.targetProfile,
  });

  @override
  Widget build(BuildContext context) {
    final fg = DeckTile.foregroundOf(context);
    final iconSide = IconTheme.of(context).size ?? 32.0;
    final boxSide = (iconSide * 1.18).clamp(28.0, 56.0);
    final cells = _buildCells(context, fg);

    return Container(
      width: boxSide,
      height: boxSide,
      padding: EdgeInsets.all((boxSide * 0.1).clamp(3.0, 5.0)),
      decoration: BoxDecoration(
        color: fg.withValues(alpha: 0.12),
        borderRadius: BorderRadius.circular((boxSide * 0.24).clamp(6.0, 12.0)),
        border: Border.all(color: fg.withValues(alpha: 0.2), width: 1),
      ),
      child: Column(
        children: [
          Expanded(
            child: Row(
              children: [
                Expanded(child: cells[0]),
                const SizedBox(width: 2.5),
                Expanded(child: cells[1]),
              ],
            ),
          ),
          const SizedBox(height: 2.5),
          Expanded(
            child: Row(
              children: [
                Expanded(child: cells[2]),
                const SizedBox(width: 2.5),
                Expanded(child: cells[3]),
              ],
            ),
          ),
        ],
      ),
    );
  }

  List<Widget> _buildCells(BuildContext context, Color fg) {
    if (source == 'profile') {
      final buttons = [...(targetProfile?.buttons ?? const <DeckButton>[])]
        ..sort((a, b) {
          final r = a.row.compareTo(b.row);
          return r != 0 ? r : a.column.compareTo(b.column);
        });
      return List.generate(4, (i) {
        if (i >= buttons.length) {
          return Container(
            decoration: BoxDecoration(
              color: fg.withValues(alpha: 0.08),
              borderRadius: BorderRadius.circular(3.5),
            ),
          );
        }
        return _MiniProfileCell(button: buttons[i], fallbackFg: fg);
      });
    }

    final List<(IconData, Color)> specs = switch (source) {
      'audio' => const [
          (Icons.volume_up, Color(0xFF3B82F6)),
          (Icons.mic, Color(0xFF10B981)),
          (Icons.tune, Color(0xFF6366F1)),
          (Icons.volume_off, Color(0xFFEF4444)),
        ],
      'media' => [
          const (Icons.skip_previous, Color(0xFF64748B)),
          (
            _isMediaPlaying() ? Icons.pause : Icons.play_arrow,
            const Color(0xFF22C55E),
          ),
          const (Icons.skip_next, Color(0xFF64748B)),
          const (Icons.music_note, Color(0xFFA855F7)),
        ],
      'webcam' => [
          const (Icons.videocam, Color(0xFFEF4444)),
          const (Icons.cameraswitch_outlined, Color(0xFF3B82F6)),
          (
            PhoneCameraController.instance.privacy.value
                ? Icons.visibility_off
                : Icons.visibility,
            const Color(0xFFF5B301),
          ),
          const (Icons.cast, Color(0xFF10B981)),
        ],
      'obs' => const [
          (Icons.movie_outlined, Color(0xFF6366F1)),
          (Icons.fiber_manual_record, Color(0xFFEF4444)),
          (Icons.sensors, Color(0xFF22C55E)),
          (Icons.videocam, Color(0xFF0EA5E9)),
        ],
      _ => const [
          (Icons.folder, Color(0xFF64748B)),
          (Icons.grid_view, Color(0xFF64748B)),
          (Icons.touch_app, Color(0xFF64748B)),
          (Icons.apps, Color(0xFF64748B)),
        ],
    };

    return [
      for (final (icon, bg) in specs)
        Container(
          decoration: BoxDecoration(
            color: bg.withValues(alpha: 0.85),
            borderRadius: BorderRadius.circular(3.5),
          ),
          alignment: Alignment.center,
          child: FittedBox(
            fit: BoxFit.scaleDown,
            child: Padding(
              padding: const EdgeInsets.all(1.5),
              child: Icon(icon, size: 11, color: Colors.white),
            ),
          ),
        ),
    ];
  }

  static bool _isMediaPlaying() {
    try {
      return Injector.get<SignalRService>().mediaPlaying.value;
    } catch (_) {
      return false;
    }
  }
}

class _MiniProfileCell extends StatelessWidget {
  final DeckButton button;
  final Color fallbackFg;

  const _MiniProfileCell({required this.button, required this.fallbackFg});

  @override
  Widget build(BuildContext context) {
    final bg = parseHexColor(button.backgroundColor) ?? fallbackFg.withValues(alpha: 0.16);
    final iconColor = bg.computeLuminance() > 0.55 ? Colors.black87 : Colors.white;

    Widget inner;
    if (button.iconBase64?.isNotEmpty ?? false) {
      inner = ButtonLook.base64Icon(button.iconBase64!, size: 11);
    } else if (button.iconName?.isNotEmpty ?? false) {
      inner = Icon(buttonIconData(button.iconName!), size: 11, color: iconColor);
    } else {
      final type = button.action?.type;
      final schema = ActionCatalog.instance.find(type);
      final data = schema != null && type != 'hotkey'
          ? schema.iconData
          : (button.dynamicType?.isNotEmpty == true ? Icons.insights : Icons.touch_app);
      inner = Icon(data, size: 11, color: iconColor);
    }

    return Container(
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(3.5),
      ),
      alignment: Alignment.center,
      child: FittedBox(
        fit: BoxFit.scaleDown,
        child: Padding(padding: const EdgeInsets.all(1.5), child: inner),
      ),
    );
  }
}
