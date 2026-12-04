# Launch copy

## One-liner

Use where a single sentence is allowed (repository description, card subtitle, form field):

> Open-source, local-first companion for the peripherals on your desk — built-in profiles for the IF-603 mouse and G535 headset, read-only HID descriptor plugins for the rest.

## git-hub.dev description

Two short paragraphs; both fit the form's description field.

> Device Companion is an open-source, local-first companion for the peripherals on your desk. The shell treats devices as profiles, not special cases: the Hrebos Osiris IF-603 mouse (battery, DPI stages, polling rate, guarded settings writes, input tester) and the Logitech G535 headset (battery, charging, write-only mic passthrough and auto-off) ship built in, and read-only JSON descriptors add battery and charging for other HID devices.
>
> Everything runs locally: no account, no cloud, no telemetry. Descriptors are data, never code — no settings writes and no input observation. Windows is verified on the built-in profiles; Linux is cross-built and packaged with native device checks still unverified. AGPL-3.0-only.

## Show HN

Title (70 characters, no marketing adjectives):

> Show HN: Local-first companion for the peripherals on your desk

Body:

> I own a Hrebos Osiris IF-603 mouse and a Logitech G535 headset and got tired of needing two vendor apps for a battery reading. Device Companion is a .NET/Avalonia desktop app that treats devices as profiles: one window, one card and one settings panel per device, with battery, charging, DPI stages, polling rate, an input tester, history and per-app side-button mappings on Windows.
>
> The built-in profiles talk to the vendor HID protocols directly over USB cable or the 2.4 GHz receiver. Writes need explicit confirmation, are backed up first, and are read back afterwards; if readback fails it does not retry blindly. Windows is verified on real hardware. Linux is cross-built and packaged but its device paths are unverified — I would rather say that than imply parity.
>
> The new part is a read-only plugin format: a strict JSON descriptor matches a HID device and declares one read query plus the reply layout for battery and charging. It cannot write settings, observe input or execute code, and the loader rejects unknown fields and reserved IDs. Built-in profiles keep their compiled codecs, so no keyboard or controller driver is claimed yet.
>
> No account, no cloud, no telemetry. AGPL-3.0-only. Repository: https://github.com/oasaph/device-companion

## r/opensource

Title:

> Device Companion: local-first peripheral companion with a read-only JSON plugin format (AGPL, .NET/Avalonia)

Body: use the git-hub.dev paragraphs, then one line on scope: "Two built-in hardware-verified profiles today; descriptors cover read-only battery/charging for other HID devices, while settings or input support needs a compiled codec."

## r/MouseReview

Title:

> I wrote an open-source companion for the IF-603 and G535, with a read-only descriptor format for other devices

Body: what the app shows for each built-in profile, that both the cable and the receiver work, that Bluetooth is input-only because the BLE mode exposes no vendor control collection, that settings writes are experimental and read back, and that Linux packages exist but are unverified on hardware. Mention that descriptor plugins are read-only battery/charging and cannot configure a mouse. Link the repository and ask for IF-603 behavior reports rather than votes.

## dev.to outline (400 characters)

> Local-first by default: a desktop app that talks to peripherals over raw HID instead of shipping a cloud account. How one shell renders any device profile, what the IF-603 protocol exposes, why every settings write is confirmed, backed up and read back, how a strict JSON descriptor adds read-only battery support without executing code, and what "Linux is cross-built only" honestly means.

## LinkedIn

> Your desk shouldn't need five vendor apps.
>
> Device Companion is an open-source, local-first companion for the peripherals you actually own. It started with the Hrebos Osiris IF-603 mouse and the Logitech G535 headset; the new shell treats devices as profiles, not special cases:
> • one window for every peripheral
> • battery, connection and history in one place
> • pointer settings where the device exposes them
> • read-only descriptor plugins for other HID devices
>
> No account. No cloud. No telemetry. Windows verified on the built-in profiles; Linux experimental. AGPL-3.0-only.
>
> The plugin format is deliberately small and data-only: a JSON descriptor matches a HID device and reads battery/charging. No code execution, no writes. If that sounds useful, the schema is in the repo — and bug reports for real devices are very welcome.
>
> github.com/oasaph/device-companion
> #OpenSource #Windows #Linux #Avalonia #LocalFirst

## Instagram caption

> Your peripherals. One honest app.
>
> Device Companion is open-source, local-first, and built to grow: the IF-603 mouse and G535 headset today, and a read-only descriptor format for other HID gear.
>
> • battery + charging
> • DPI, polling and input tester (pointer)
> • history, per-device settings, light/dark
> • no account, no cloud, no telemetry
>
> Windows verified; Linux experimental. AGPL-3.0-only.
> Link in bio: github.com/oasaph/device-companion
> #opensource #desksetup #gamingmouse #logitechg535 #avalonia #dotnet #localfirst #techtok

## Português (Brasil)

Um parágrafo para o formulário do git-hub.dev:

> O Device Companion é um aplicativo desktop de código aberto e local-first para os periféricos da sua mesa. Trata dispositivos como perfis: o mouse Hrebos Osiris IF-603 (bateria, estágios de DPI, taxa de polling, gravações de configuração confirmadas e testador de entrada) e o headset Logitech G535 (bateria, carregamento, passagem do microfone e desligamento automático somente escrita) vêm embutidos, e descritores JSON somente leitura adicionam bateria e carregamento para outros dispositivos HID. Tudo roda localmente: sem conta, sem nuvem, sem telemetria. Descritores são dados, nunca código — sem gravação de configurações e sem observação de entrada. O Windows é verificado nos perfis embutidos; o Linux é compilado e empacotado, mas as verificações com dispositivo nativo seguem não confirmadas. Licença AGPL-3.0-only.