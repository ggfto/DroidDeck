import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/stream_deck/actions/editors/action_editor.dart';
import 'package:droiddeck/src/stream_deck/actions/editors/open_profile_action_editor.dart';
import 'package:droiddeck/src/stream_deck/buttons/button_look.dart';
import 'package:droiddeck/src/stream_deck/buttons/folder_button.dart';
import 'package:droiddeck/src/stream_deck/widgets/folder_popup_dialog.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('folderSourceOf e isPopupFolderAction distinguem pasta clássica de popup', () {
    expect(folderSourceOf(const {}), 'profile');
    expect(folderSourceOf(const {'source': 'audio'}), 'audio');
    expect(folderSourceOf(const {'source': 'media'}), 'media');
    expect(folderSourceOf(const {'source': 'webcam'}), 'webcam');
    expect(folderSourceOf(const {'source': 'obs'}), 'obs');

    // Pasta clássica (sem popup=true) mantém abertura em tela cheia.
    expect(
      isPopupFolderAction(DeckAction(type: 'open_profile', parameters: {'profileId': 'p1'})),
      isFalse,
    );
    // Pasta de perfil com popup=true abre flutuante.
    expect(
      isPopupFolderAction(
          DeckAction(type: 'open_profile', parameters: {'profileId': 'p1', 'popup': 'true'})),
      isTrue,
    );
    // Pastas dinâmicas sempre abrem em popup.
    expect(
      isPopupFolderAction(DeckAction(type: 'open_profile', parameters: {'source': 'audio'})),
      isTrue,
    );
    expect(
      isPopupFolderAction(DeckAction(type: 'open_profile', parameters: {'source': 'webcam'})),
      isTrue,
    );
  });

  testWidgets('FolderButtonRenderer desenha prévia 2×2 e rótulo do perfil alvo', (tester) async {
    final target = DeckProfile(
      id: 'p_tools',
      name: 'Ferramentas',
      buttons: [
        DeckButton(
          id: 'b1',
          row: 0,
          column: 0,
          label: 'Play',
          iconName: 'play',
          backgroundColor: '#22C55E',
        ),
        DeckButton(
          id: 'b2',
          row: 0,
          column: 1,
          label: 'Mic',
          iconName: 'mic',
          backgroundColor: '#3B82F6',
        ),
      ],
    );
    final trigger = DeckButton(
      id: 'folder1',
      row: 0,
      column: 0,
      action: DeckAction(
        type: 'open_profile',
        parameters: {'profileId': 'p_tools', 'popup': 'true'},
      ),
    );

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: DeckProfilesScope(
            profiles: [target],
            child: SizedBox(
              width: 110,
              height: 110,
              child: const FolderButtonRenderer().build(
                ButtonLook(button: trigger, onTap: () {}, onLongPress: () {}),
              ),
            ),
          ),
        ),
      ),
    );

    expect(find.text('Ferramentas'), findsOneWidget);
    expect(find.byIcon(Icons.play_arrow), findsOneWidget);
    expect(find.byIcon(Icons.mic), findsOneWidget);
  });

  testWidgets('showFolderPopup exibe os botões da pasta e executa ao tocar', (tester) async {
    final inner = DeckButton(
      id: 'inner_1',
      row: 0,
      column: 0,
      label: 'Ação Interna',
      iconName: 'bolt',
    );
    final target = DeckProfile(id: 'p_pop', name: 'Atalhos', buttons: [inner]);
    final trigger = DeckButton(
      id: 'folder_btn',
      row: 0,
      column: 0,
      label: 'Meus Atalhos',
      action: DeckAction(
        type: 'open_profile',
        parameters: {'profileId': 'p_pop', 'popup': 'true', 'closeOnTap': 'true'},
      ),
    );

    DeckButton? pressed;
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Builder(
            builder: (context) => ElevatedButton(
              onPressed: () => showFolderPopup(
                context: context,
                triggerButton: trigger,
                profiles: [target],
                onPressButton: (b) => pressed = b,
              ),
              child: const Text('Abrir'),
            ),
          ),
        ),
      ),
    );

    await tester.tap(find.text('Abrir'));
    await tester.pumpAndSettle();

    expect(find.text('Meus Atalhos'), findsOneWidget);
    expect(find.text('Ação Interna'), findsOneWidget);

    await tester.tap(find.text('Ação Interna'));
    await tester.pumpAndSettle();

    expect(pressed?.id, 'inner_1');
    // closeOnTap=true fecha o popup após o toque.
    expect(find.text('Ação Interna'), findsNothing);
  });

  testWidgets('OpenProfileActionEditor alterna fonte e emite parâmetros corretos', (tester) async {
    Map<String, String> latest = {};
    String? suggested;
    final profiles = [DeckProfile(id: 'p1', name: 'Trabalho', buttons: [])];

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SingleChildScrollView(
            child: OpenProfileActionEditor(
              args: ActionEditorArgs(
                initial: const {},
                profiles: profiles,
                remote: false,
                onChanged: (p) => latest = p,
                suggestLabel: (l) => suggested = l,
                suggestIcon: (_) {},
              ),
            ),
          ),
        ),
      ),
    );

    // Escolhe "Áudio e volumes de apps" no dropdown de conteúdo.
    await tester.tap(find.text('Pasta de botões (perfil)'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Áudio e volumes de apps').last);
    await tester.pumpAndSettle();

    expect(latest['source'], 'audio');
    expect(latest['popup'], 'true');
    expect(suggested, 'Áudio');
  });
}
