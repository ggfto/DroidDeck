import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/material.dart';

import 'button_look.dart';
import 'colors.dart';

/// Ações do Windows: "trocar áudio" acende quando o dispositivo já é o padrão;
/// "conta-gotas" mostra a última cor capturada sob o cursor.
class WindowsButtonRenderer extends ButtonRenderer {
  const WindowsButtonRenderer();

  @override
  Widget build(ButtonLook look) {
    final ws = Injector.get<SignalRService>().stateOf('ReceiveWindowsState');
    final params = look.params;
    IconData icon;
    String label;
    var active = false;
    Color? activeColor;
    switch (look.op('setDefaultAudio')) {
      case 'colorpicker':
        final hex = ws['lastPickedHex'] as String?;
        final formatted = ws['lastPickedColor'] as String?;
        icon = Icons.colorize;
        label = (formatted != null && formatted.isNotEmpty) ? formatted : tr('Conta-gotas');
        if (hex != null && hex.isNotEmpty) {
          active = true;
          activeColor = parseHexColor(hex);
        }
      case 'snapleft':
        (icon, label) = (Icons.align_horizontal_left, tr('Esquerda'));
      case 'snapright':
        (icon, label) = (Icons.align_horizontal_right, tr('Direita'));
      case 'maximize':
        (icon, label) = (Icons.crop_square, tr('Maximizar'));
      case 'minimize':
        (icon, label) = (Icons.minimize, tr('Minimizar'));
      case 'movenextmonitor':
        (icon, label) = (Icons.monitor, tr('Outro monitor'));
      case 'superaltf4':
        (icon, label) = (Icons.dangerous_outlined, tr('Fechar à força'));
      case 'restartexplorer':
        (icon, label) = (Icons.refresh, tr('Reiniciar Explorer'));
      case 'clearclipboard':
        (icon, label) = (Icons.content_paste_off, tr('Limpar área'));
      case 'lock':
        (icon, label) = (Icons.lock, tr('Travar'));
      case 'sleep':
        (icon, label) = (Icons.bedtime, tr('Suspender'));
      case 'hibernate':
        (icon, label) = (Icons.nights_stay, tr('Hibernar'));
      case 'displayoff':
        (icon, label) = (Icons.desktop_access_disabled, tr('Desligar tela'));
      case 'restart':
        (icon, label) = (Icons.restart_alt, tr('Reiniciar'));
      case 'shutdown':
        (icon, label) = (Icons.power_settings_new, tr('Desligar'));
      default:
        final input = params['deviceKind'] == 'input';
        final current = ws[input ? 'defaultInput' : 'defaultOutput'];
        final alt = params['altDeviceId'];
        final hasAlt = alt != null && alt.isNotEmpty && alt != 'none';
        // Com alternância, o ícone diz qual dos dois está valendo; sem ela, o botão
        // acende quando o dispositivo escolhido já é o padrão.
        final onMain = current != null && current == params['deviceId'];
        active = !hasAlt && onMain;
        icon = input ? Icons.mic : (hasAlt && !onMain ? Icons.speaker : Icons.headphones);
        label = input ? tr('Microfone') : tr('Saída de áudio');
    }
    return look.tile(
      active: active,
      activeColor: activeColor,
      icon: look.hasOwnIcon ? look.icon() : Icon(icon, size: 30),
      label: look.ownLabel ?? label,
    );
  }
}
