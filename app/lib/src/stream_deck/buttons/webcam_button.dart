import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/material.dart';

import 'button_look.dart';

/// Ação de privacidade da câmera do celular: acende quando a câmera está pausada
/// (exibindo a logo do DroidDeck no PC).
class WebcamButtonRenderer extends ButtonRenderer {
  const WebcamButtonRenderer();

  @override
  Widget build(ButtonLook look) {
    final state = Injector.get<SignalRService>().stateOf('ReceiveWebcamState');
    final privacy = state['privacy'] == true;
    final op = look.op('togglePrivacy');

    final active = switch (op) {
      'privacyoff' => !privacy,
      _ => privacy,
    };
    final icon = privacy ? Icons.videocam_off : Icons.videocam;
    final defaultLabel = switch (op) {
      'privacyon' => tr('Pausar câmera'),
      'privacyoff' => tr('Retomar câmera'),
      _ => privacy ? tr('Câmera pausada') : tr('Pausar câmera'),
    };

    return look.tile(
      active: active,
      icon: look.hasOwnIcon ? look.icon() : Icon(icon, size: 30),
      label: look.ownLabel ?? defaultLabel,
    );
  }
}
