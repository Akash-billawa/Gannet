import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:url_launcher/url_launcher.dart';

/// Compile-time gate for store builds.
const bool showSupportCard = true;

/// Support and repository URLs.
const String buyMeACoffeeUrl = 'https://buymeacoffee.com/akash_billawa';
const String gitHubRepoUrl = 'https://github.com/Akash-billawa/Gannet';

/// Localized strings for [SupportCard] without external l10n dependencies.
class SupportStrings {
  const SupportStrings({
    required this.title,
    required this.body,
    required this.button,
    required this.github,
    required this.openFailed,
    required this.buttonAccessibleName,
  });

  final String title;
  final String body;
  final String button;
  final String github;
  final String openFailed;
  final String buttonAccessibleName;

  static const SupportStrings _en = SupportStrings(
    title: 'Support Gannet',
    body:
        'Gannet is free, with no ads and no telemetry. If it saves you time, you can buy me a coffee.',
    button: 'Buy me a coffee',
    github: 'Star on GitHub',
    openFailed: "Couldn't open your browser. Link copied.",
    buttonAccessibleName: 'Buy me a coffee, opens in your browser',
  );

  static const Map<String, SupportStrings> byLanguage =
      <String, SupportStrings>{
    'en': _en,
    'es': SupportStrings(
      title: 'Apoya a Gannet',
      body:
          'Gannet es gratuito, sin anuncios ni telemetría. Si te ahorra tiempo, puedes invitarme a un café.',
      button: 'Cómprame un café',
      github: 'Destacar en GitHub',
      openFailed: 'No se pudo abrir tu navegador. Enlace copiado.',
      buttonAccessibleName: 'Cómprame un café, se abre en tu navegador',
    ),
    'de': SupportStrings(
      title: 'Gannet unterstützen',
      body:
          'Gannet ist kostenlos, ohne Werbung und ohne Telemetrie. Wenn es dir Zeit spart, kannst du mir einen Kaffee ausgeben.',
      button: 'Kauf mir einen Kaffee',
      github: 'Auf GitHub mit Stern markieren',
      openFailed: 'Browser konnte nicht geöffnet werden. Link kopiert.',
      buttonAccessibleName: 'Kauf mir einen Kaffee, wird im Browser geöffnet',
    ),
    'fr': SupportStrings(
      title: 'Soutenir Gannet',
      body:
          "Gannet est gratuit, sans publicité ni télémétrie. S'il vous fait gagner du temps, vous pouvez m'offrir un café.",
      button: 'Offrez-moi un café',
      github: 'Mettre une étoile sur GitHub',
      openFailed: "Impossible d'ouvrir votre navigateur. Lien copié.",
      buttonAccessibleName:
          "Offrez-moi un café, s'ouvre dans votre navigateur",
    ),
    'ru': SupportStrings(
      title: 'Поддержать Gannet',
      body:
          'Gannet бесплатен: без рекламы и телеметрии. Если он экономит ваше время, вы можете купить мне кофе.',
      button: 'Купить мне кофе',
      github: 'Отметить звездой на GitHub',
      openFailed: 'Не удалось открыть браузер. Ссылка скопирована.',
      buttonAccessibleName: 'Купить мне кофе, откроется в браузере',
    ),
  };

  /// Returns strings for [locale]'s language code, falling back to English.
  factory SupportStrings.forLocale(Locale locale) {
    return byLanguage[locale.languageCode] ?? _en;
  }
}

/// Testable seam for opening external URLs.
abstract class UrlLauncher {
  Future<bool> open(String url);
}

/// Default [UrlLauncher] backed by `package:url_launcher`.
class UrlLauncherImpl implements UrlLauncher {
  @override
  Future<bool> open(String url) async {
    try {
      return await launchUrl(
        Uri.parse(url),
        mode: LaunchMode.externalApplication,
      );
    } catch (_) {
      return false;
    }
  }
}

/// Card inviting users to support Gannet via Buy Me a Coffee or GitHub.
class SupportCard extends StatefulWidget {
  const SupportCard({super.key, required this.launcher});

  final UrlLauncher launcher;

  @override
  State<SupportCard> createState() => _SupportCardState();
}

class _SupportCardState extends State<SupportCard> {
  bool _failed = false;
  bool _githubHovered = false;

  Future<void> _open(String url) async {
    setState(() {
      _failed = false;
    });
    final ok = await widget.launcher.open(url);
    if (!mounted) {
      return;
    }
    if (!ok && mounted) {
      setState(() {
        _failed = true;
      });
      try {
        await Clipboard.setData(ClipboardData(text: url));
      } catch (_) {}
    }
  }

  @override
  Widget build(BuildContext context) {
    final strings = SupportStrings.forLocale(Localizations.localeOf(context));
    final colorScheme = Theme.of(context).colorScheme;
    final disableAnimations = MediaQuery.of(context).disableAnimations;

    return Container(
      decoration: BoxDecoration(
        color: colorScheme.surfaceContainerLow,
        border: Border.all(color: colorScheme.outlineVariant),
        borderRadius: BorderRadius.circular(14),
      ),
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: <Widget>[
          Row(
            children: <Widget>[
              Image.asset(
                'assets/gannet-mark.png',
                width: 32,
                height: 32,
              ),
              const SizedBox(width: 14),
              Expanded(
                child: Text(
                  strings.title,
                  style: TextStyle(
                    fontSize: 15,
                    fontWeight: FontWeight.w600,
                    color: colorScheme.onSurface,
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 8),
          Text(
            strings.body,
            style: TextStyle(
              fontSize: 13,
              height: 1.4,
              color: colorScheme.onSurfaceVariant,
            ),
          ),
          const SizedBox(height: 14),
          Semantics(
            label: strings.buttonAccessibleName,
            button: true,
            child: ElevatedButton(
              onPressed: () => _open(buyMeACoffeeUrl),
              style: ButtonStyle(
                minimumSize: const WidgetStatePropertyAll<Size>(
                  Size.fromHeight(48),
                ),
                elevation: const WidgetStatePropertyAll<double>(0),
                backgroundColor: WidgetStateProperty.resolveWith<Color>(
                  (Set<WidgetState> states) {
                    if (states.contains(WidgetState.pressed)) {
                      return const Color(0xFFE8C700);
                    }
                    if (states.contains(WidgetState.hovered)) {
                      return const Color(0xFFF2D200);
                    }
                    return const Color(0xFFFFDD00);
                  },
                ),
                foregroundColor: const WidgetStatePropertyAll<Color>(
                  Colors.black,
                ),
                shape: WidgetStatePropertyAll<OutlinedBorder>(
                  RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(10),
                  ),
                ),
                padding: const WidgetStatePropertyAll<EdgeInsetsGeometry>(
                  EdgeInsets.symmetric(horizontal: 16),
                ),
                animationDuration: disableAnimations
                    ? Duration.zero
                    : const Duration(milliseconds: 120),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: <Widget>[
                  const SizedBox(
                    width: 18,
                    height: 18,
                    child: CustomPaint(
                      painter: _BuyMeACoffeeCupPainter(),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Text(
                    strings.button,
                    style: const TextStyle(
                      fontSize: 14,
                      fontWeight: FontWeight.w600,
                    ),
                  ),
                ],
              ),
            ),
          ),
          Align(
            alignment: Alignment.centerRight,
            child: TextButton.icon(
              onPressed: () => _open(gitHubRepoUrl),
              onHover: (bool hovered) {
                if (_githubHovered != hovered) {
                  setState(() {
                    _githubHovered = hovered;
                  });
                }
              },
              style: TextButton.styleFrom(
                foregroundColor: colorScheme.onSurfaceVariant,
              ),
              icon: const Icon(Icons.star_outline, size: 14),
              label: Text(
                strings.github,
                style: TextStyle(
                  decoration: _githubHovered
                      ? TextDecoration.underline
                      : TextDecoration.none,
                ),
              ),
            ),
          ),
          if (_failed)
            Padding(
              padding: const EdgeInsets.only(top: 10),
              child: Text(
                strings.openFailed,
                style: TextStyle(
                  fontSize: 12.5,
                  color: colorScheme.onSurfaceVariant,
                ),
              ),
            ),
        ],
      ),
    );
  }
}

/// Home-screen section wrapping [SupportCard] behind the [showSupportCard] gate.
class SupportAboutSection extends StatelessWidget {
  const SupportAboutSection({
    super.key,
    required this.launcher,
    this.visible = showSupportCard,
  });

  final UrlLauncher launcher;
  final bool visible;

  @override
  Widget build(BuildContext context) {
    if (!visible) {
      return const SizedBox.shrink();
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: <Widget>[
        Padding(
          padding: const EdgeInsets.fromLTRB(0, 16, 0, 0),
          child: Text(
            'About Gannet',
            style: Theme.of(context).textTheme.titleSmall,
          ),
        ),
        Padding(
          padding: const EdgeInsets.fromLTRB(0, 8, 0, 16),
          child: SupportCard(launcher: launcher),
        ),
      ],
    );
  }
}

// Translated directly from C:\Users\Akash\Downloads\buymeacoffee.svg (24x24 viewBox)
// with unmodified path geometry.
class _BuyMeACoffeeCupPainter extends CustomPainter {
  const _BuyMeACoffeeCupPainter();

  @override
  void paint(Canvas canvas, Size size) {
    canvas.save();
    canvas.scale(size.width / 24.0, size.height / 24.0);

    final path = Path()
      ..moveTo(20.216, 6.415)
      ..lineTo(20.084, 5.749)
      ..cubicTo(19.965, 5.151, 19.696, 4.586, 19.083, 4.370)
      ..cubicTo(18.886, 4.301, 18.663, 4.272, 18.513, 4.129)
      ..cubicTo(18.361, 3.986, 18.317, 3.763, 18.282, 3.557)
      ..cubicTo(18.217, 3.179, 18.157, 2.801, 18.090, 2.424)
      ..cubicTo(18.033, 2.099, 17.988, 1.734, 17.840, 1.437)
      ..cubicTo(17.645, 1.037, 17.243, 0.803, 16.844, 0.649)
      ..arcToPoint(
        const Offset(16.218, 0.455),
        radius: const Radius.elliptical(5.723, 5.723),
        rotation: 0.0,
        largeArc: false,
        clockwise: false,
      )
      ..cubicTo(15.218, 0.192, 14.168, 0.095, 13.141, 0.039)
      ..arcToPoint(
        const Offset(9.441, 0.101),
        radius: const Radius.elliptical(25.834, 25.834),
        rotation: 0.0,
        largeArc: false,
        clockwise: false,
      )
      ..cubicTo(8.526, 0.184, 7.561, 0.285, 6.691, 0.601)
      ..cubicTo(6.373, 0.717, 6.045, 0.857, 5.803, 1.102)
      ..cubicTo(5.506, 1.404, 5.410, 1.872, 5.626, 2.248)
      ..cubicTo(5.780, 2.515, 6.041, 2.704, 6.318, 2.828)
      ..cubicTo(6.678, 2.990, 7.055, 3.112, 7.441, 3.194)
      ..cubicTo(8.516, 3.432, 9.630, 3.525, 10.728, 3.564)
      ..cubicTo(11.946, 3.614, 13.165, 3.574, 14.378, 3.446)
      ..cubicTo(14.677, 3.413, 14.976, 3.373, 15.274, 3.327)
      ..cubicTo(15.626, 3.273, 15.852, 2.814, 15.748, 2.493)
      ..cubicTo(15.624, 2.110, 15.291, 1.962, 14.914, 2.020)
      ..cubicTo(14.448, 2.094, 13.954, 2.128, 13.532, 2.166)
      ..cubicTo(12.355, 2.246, 11.174, 2.248, 9.996, 2.172)
      ..arcToPoint(
        const Offset(8.839, 2.065),
        radius: const Radius.elliptical(22.228, 22.228),
        rotation: 0.0,
        largeArc: false,
        clockwise: true,
      )
      ..cubicTo(8.753, 2.055, 8.659, 2.040, 8.581, 2.029)
      ..cubicTo(8.338, 1.993, 8.097, 1.949, 7.857, 1.899)
      ..cubicTo(7.746, 1.872, 7.746, 1.714, 7.857, 1.687)
      ..lineTo(7.862, 1.687)
      ..cubicTo(8.139, 1.627, 8.419, 1.579, 8.700, 1.540)
      ..lineTo(8.702, 1.540)
      ..cubicTo(8.833, 1.531, 8.965, 1.508, 9.096, 1.492)
      ..arcToPoint(
        const Offset(12.522, 1.372),
        radius: const Radius.elliptical(25.076, 25.076),
        rotation: 0.0,
        largeArc: false,
        clockwise: true,
      )
      ..cubicTo(13.196, 1.391, 13.869, 1.439, 14.539, 1.516)
      ..lineTo(14.767, 1.547)
      ..cubicTo(15.034, 1.587, 15.300, 1.635, 15.565, 1.692)
      ..cubicTo(15.957, 1.777, 16.460, 1.805, 16.635, 2.234)
      ..cubicTo(16.690, 2.371, 16.715, 2.522, 16.746, 2.665)
      ..lineTo(17.065, 4.149)
      ..arcToPoint(
        const Offset(16.866, 4.433),
        radius: const Radius.elliptical(0.237, 0.237),
        rotation: 0.0,
        largeArc: false,
        clockwise: true,
      )
      ..lineTo(16.863, 4.433)
      ..cubicTo(16.826, 4.439, 16.788, 4.443, 16.751, 4.448)
      ..arcToPoint(
        const Offset(12.008, 4.743),
        radius: const Radius.elliptical(36.704, 36.704),
        rotation: 0.0,
        largeArc: false,
        clockwise: true,
      )
      ..arcToPoint(
        const Offset(7.309, 4.439),
        radius: const Radius.elliptical(37.059, 37.059),
        rotation: 0.0,
        largeArc: false,
        clockwise: true,
      )
      ..cubicTo(7.169, 4.422, 7.016, 4.397, 6.892, 4.379)
      ..cubicTo(6.566, 4.331, 6.243, 4.271, 5.919, 4.218)
      ..cubicTo(5.526, 4.153, 5.151, 4.186, 4.796, 4.379)
      ..cubicTo(4.506, 4.539, 4.269, 4.783, 4.121, 5.080)
      ..cubicTo(3.967, 5.396, 3.922, 5.740, 3.854, 6.080)
      ..cubicTo(3.785, 6.420, 3.678, 6.787, 3.719, 7.136)
      ..cubicTo(3.806, 7.889, 4.332, 8.501, 5.089, 8.638)
      ..arcToPoint(
        const Offset(16.432, 9.014),
        radius: const Radius.elliptical(39.690, 39.690),
        rotation: 0.0,
        largeArc: false,
        clockwise: false,
      )
      ..arcToPoint(
        const Offset(16.967, 9.544),
        radius: const Radius.elliptical(0.483, 0.483),
        rotation: 0.0,
        largeArc: false,
        clockwise: true,
      )
      ..lineTo(16.896, 10.241)
      ..lineTo(15.878, 20.148)
      ..cubicTo(15.837, 20.558, 15.831, 20.980, 15.753, 21.385)
      ..cubicTo(15.631, 22.022, 15.200, 22.413, 14.571, 22.556)
      ..cubicTo(13.994, 22.687, 13.406, 22.756, 12.815, 22.761)
      ..cubicTo(12.159, 22.765, 11.505, 22.736, 10.849, 22.739)
      ..cubicTo(10.150, 22.743, 9.293, 22.679, 8.754, 22.159)
      ..cubicTo(8.279, 21.701, 8.214, 20.985, 8.149, 20.366)
      ..lineTo(7.418, 13.353)
      ..lineTo(7.096, 10.259)
      ..cubicTo(7.059, 9.908, 6.810, 9.564, 6.418, 9.581)
      ..cubicTo(6.082, 9.596, 5.700, 9.881, 5.740, 10.260)
      ..lineTo(5.968, 12.445)
      ..lineTo(6.917, 21.557)
      ..cubicTo(7.064, 22.901, 8.091, 23.625, 9.363, 23.829)
      ..cubicTo(10.105, 23.949, 10.866, 23.973, 11.620, 23.985)
      ..cubicTo(12.586, 24.001, 13.562, 24.038, 14.512, 23.863)
      ..cubicTo(15.920, 23.605, 16.977, 22.665, 17.128, 21.206)
      ..cubicTo(17.468, 17.874, 17.811, 14.543, 18.152, 11.211)
      ..lineTo(18.367, 9.124)
      ..arcToPoint(
        const Offset(18.757, 8.698),
        radius: const Radius.elliptical(0.484, 0.484),
        rotation: 0.0,
        largeArc: false,
        clockwise: true,
      )
      ..cubicTo(19.159, 8.620, 19.544, 8.486, 19.831, 8.180)
      ..cubicTo(20.286, 7.692, 20.377, 7.056, 20.216, 6.414)
      ..close()
      ..moveTo(18.738, 7.187)
      ..cubicTo(18.593, 7.324, 18.375, 7.388, 18.160, 7.420)
      ..cubicTo(15.744, 7.779, 13.294, 7.960, 10.852, 7.880)
      ..cubicTo(9.104, 7.820, 7.375, 7.626, 5.645, 7.382)
      ..cubicTo(5.475, 7.358, 5.292, 7.327, 5.175, 7.202)
      ..cubicTo(4.955, 6.966, 5.064, 6.492, 5.121, 6.207)
      ..cubicTo(5.173, 5.947, 5.273, 5.598, 5.584, 5.561)
      ..cubicTo(6.068, 5.504, 6.630, 5.709, 7.110, 5.781)
      ..cubicTo(7.687, 5.869, 8.266, 5.940, 8.847, 5.993)
      ..cubicTo(11.327, 6.219, 13.849, 6.183, 16.319, 5.853)
      ..cubicTo(16.769, 5.793, 17.218, 5.723, 17.664, 5.643)
      ..cubicTo(18.063, 5.571, 18.504, 5.437, 18.744, 5.849)
      ..cubicTo(18.910, 6.130, 18.932, 6.506, 18.906, 6.823)
      ..arcToPoint(
        const Offset(18.737, 7.187),
        radius: const Radius.elliptical(0.544, 0.544),
        rotation: 0.0,
        largeArc: false,
        clockwise: true,
      )
      ..close()
      ..moveTo(12.579, 11.087)
      ..cubicTo(11.717, 11.457, 10.739, 11.875, 9.470, 11.875)
      ..arcToPoint(
        const Offset(7.901, 11.658),
        radius: const Radius.elliptical(5.884, 5.884),
        rotation: 0.0,
        largeArc: false,
        clockwise: true,
      )
      ..lineTo(8.778, 20.662)
      ..cubicTo(8.843, 21.442, 9.495, 22.042, 10.278, 22.042)
      ..cubicTo(10.278, 22.042, 11.521, 22.107, 11.936, 22.107)
      ..cubicTo(12.383, 22.107, 13.722, 22.042, 13.722, 22.042)
      ..cubicTo(14.505, 22.042, 15.156, 21.442, 15.221, 20.662)
      ..lineTo(16.161, 10.712)
      ..arcToPoint(
        const Offset(14.839, 10.474),
        radius: const Radius.elliptical(3.996, 3.996),
        rotation: 0.0,
        largeArc: false,
        clockwise: false,
      )
      ..cubicTo(14.013, 10.474, 13.348, 10.758, 12.579, 11.087)
      ..close();

    final paint = Paint()
      ..color = Colors.white
      ..style = PaintingStyle.fill;

    canvas.drawPath(path, paint);
    canvas.restore();
  }

  @override
  bool shouldRepaint(covariant _BuyMeACoffeeCupPainter oldDelegate) => false;
}
