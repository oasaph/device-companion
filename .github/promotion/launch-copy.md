# Launch copy

## One-liner

Use where a single sentence is allowed (repository description, card subtitle, form field):

> Open-source companion for the Hrebos Osiris IF-603: battery, DPI, polling rate, input testing and mappings — local-first.

## git-hub.dev description

Two short paragraphs; both fit the form's description field.

> Device Companion is an open-source desktop app for the Hrebos Osiris IF-603 mouse. It shows battery and charging state, DPI stages and polling rate, visualizes buttons, wheel and movement, keeps a battery history, and edits settings with confirmation and readback verification; on Windows it maps side buttons per application.
>
> Everything runs locally: no account, no cloud, no telemetry. Windows is verified over USB cable and receiver; Linux is cross-built and packaged, with native device checks still unverified. AGPL-3.0-only.

## Show HN

Title (70 characters, no marketing adjectives):

> Show HN: Local-first companion for one specific gaming mouse

Body:

> I own a Hrebos Osiris IF-603 and got tired of needing vendor software for a battery reading. Device Companion is a .NET/Avalonia desktop app for that one model: battery and charging, DPI stages, polling rate, an input tester that draws what the mouse is doing, battery history and per-app side-button mappings on Windows.
>
> It reads and writes the vendor HID protocol directly over USB cable or the 2.4 GHz receiver. Writes need explicit confirmation, are backed up first, and are read back afterwards; if readback fails it does not retry blindly. Windows is verified on real hardware over both transports. Linux is cross-built and packaged but its device paths are unverified — I would rather say that than imply parity.
>
> No account, no cloud, no telemetry. AGPL-3.0-only. Repository: https://github.com/oasaph/device-companion

## r/opensource

Title:

> Device Companion: local-first companion app for a single mouse model (AGPL, .NET/Avalonia)

Body: use the git-hub.dev paragraphs, then one line on scope: "It supports exactly one model today; the driver split exists so other peripherals can be added, not because they already work."

## r/MouseReview

Title:

> I wrote an open-source app for the Hrebos Osiris IF-603: battery, DPI stages, polling rate, input tester

Body: what the app shows, that both the cable and the receiver work, that Bluetooth is input-only because the BLE mode exposes no vendor control collection, that settings writes are experimental and read back, and that Linux packages exist but are unverified on hardware. Link the repository and ask for IF-603 behavior reports rather than votes.

## dev.to outline (400 characters)

> Local-first by default: a desktop app that talks to one mouse over raw HID instead of shipping a cloud account. What the IF-603 protocol exposes, why every settings write is confirmed, backed up and read back, how a headless Avalonia harness renders the tray states and view screenshots for CI, and what "Linux is cross-built only" honestly means.

## Português (Brasil)

Um parágrafo para o formulário do git-hub.dev:

> O Device Companion é um aplicativo desktop de código aberto para o mouse Hrebos Osiris IF-603. Mostra bateria e carregamento, estágios de DPI e taxa de polling, visualiza botões, roda e movimento, mantém um histórico de bateria e altera configurações com confirmação e leitura de verificação; no Windows, mapeia os botões laterais por aplicativo. Tudo roda localmente: sem conta, sem nuvem, sem telemetria. O Windows é verificado por cabo USB e receptor; o Linux é compilado e empacotado, mas as verificações com dispositivo nativo seguem não confirmadas. Licença AGPL-3.0-only.
