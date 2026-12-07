import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/ui/support_card.dart';

class _FakeUrlLauncher implements UrlLauncher {
  _FakeUrlLauncher({this.result = true});

  bool result;
  final List<String> opened = <String>[];

  @override
  Future<bool> open(String url) async {
    opened.add(url);
    return result;
  }
}

void main() {
  testWidgets('renders title and button', (WidgetTester tester) async {
    final fake = _FakeUrlLauncher();
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SupportCard(launcher: fake),
        ),
      ),
    );

    expect(find.text('Support Gannet'), findsOneWidget);
    expect(find.text('Buy me a coffee'), findsOneWidget);
  });

  testWidgets('tap calls launcher with exact URI', (WidgetTester tester) async {
    final fake = _FakeUrlLauncher();
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SupportCard(launcher: fake),
        ),
      ),
    );

    await tester.tap(find.text('Buy me a coffee'));
    await tester.pump();
    await tester.pump(Duration.zero);

    expect(fake.opened, <String>['https://buymeacoffee.com/akash_billawa']);
  });

  testWidgets('failure shows message', (WidgetTester tester) async {
    final fake = _FakeUrlLauncher(result: false);
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SupportCard(launcher: fake),
        ),
      ),
    );

    await tester.tap(find.text('Buy me a coffee'));
    await tester.pump();
    await tester.pump(Duration.zero);

    expect(
      find.text("Couldn't open your browser. Link copied."),
      findsOneWidget,
    );
  });

  testWidgets('semantics label present', (WidgetTester tester) async {
    final fake = _FakeUrlLauncher();
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SupportCard(launcher: fake),
        ),
      ),
    );

    expect(
      find.bySemanticsLabel('Buy me a coffee, opens in your browser'),
      findsOneWidget,
    );
  });

  testWidgets('absent when flag false', (WidgetTester tester) async {
    final fake = _FakeUrlLauncher();
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SupportAboutSection(launcher: fake, visible: false),
        ),
      ),
    );

    expect(find.text('Support Gannet'), findsNothing);
    expect(find.text('About Gannet'), findsNothing);
  });

  testWidgets('uses localized strings for es locale', (
    WidgetTester tester,
  ) async {
    final fake = _FakeUrlLauncher();
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Builder(
            builder: (BuildContext context) => Localizations.override(
              context: context,
              locale: const Locale('es'),
              child: SupportCard(launcher: fake),
            ),
          ),
        ),
      ),
    );

    expect(find.text('Apoya a Gannet'), findsOneWidget);
  });
}
