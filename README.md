# Sonatry.NoteTaker

[Sonatry](https://github.com/ToxaKZ/Sonatry#readme) / [Run from source](#run-from-source) · [Tests](#tests) · [MIT](LICENSE)

Import a WAV, search a transcript and play a line in context. Keep notes with the meeting or export subtitles. NoteTaker runs its own local Sonatry host. Recording and transcription work without a server or provider key.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset=".github/notetaker-dark.png">
  <img src=".github/notetaker-light.png" width="100%" alt="Sonatry NoteTaker showing a timestamped conversation about editing a podcast">
</picture>

*Fictional podcast session with example speaker labels. The interface is in Russian. Automatic speaker identification is not included.*

[Start with a public recording](https://github.com/ToxaKZ/Sonatry#open-the-desktop-app) · [Build a macOS app](#build-a-local-macos-application)

Version `0.2.0-alpha.1` uses .NET 10 and Avalonia 12.2. The tested platform is macOS ARM64. NoteTaker embeds [Sonatry.Net.Host](https://github.com/ToxaKZ/Sonatry.Net#optional-application-host) with the same [plugin composition](https://github.com/ToxaKZ/Sonatry.Plugins) as the standalone server.

[Sonatry.Core](https://github.com/ToxaKZ/Sonatry.Core) transcribes the audio.
[Sonatry.Data](https://github.com/ToxaKZ/Sonatry.Data) stores the transcript, notes and audio
for search and playback. Both libraries run locally in the desktop process.

## Use the application

- **Импорт** opens a WAV recording using the selected profile. The transcript
  shows actual local ASR output. **Новая встреча** selects audio sources,
  devices and a profile. **Стоп** drains the source and transcribes the tail;
  **Ещё → Прервать обработку** interrupts the selected session.
  The `capture` profile uses five-second chunks for live transcription; the
  default `local` profile uses thirty-second chunks.
- Before recording, expand **Параметры распознавания** to see the active
  profile's language, recognizer, segmenter and maximum window.
  **Настроить профили** opens the existing editor without resetting selected
  sources or devices. Saved changes awaiting application are shown separately.
  The window limit bounds one audio input to recognition; it is independent
  of screen refresh. Short windows can split phrases and reduce context.
- Select a transcript segment to inspect its source or play its retained audio.
  Search opens the matching meeting and segment. Export supports Markdown,
  JSON, SRT and WebVTT.
- Notes belong to each meeting. Save checks the stored revision. Closing with
  unsaved changes offers save all, discard or cancel; a conflict preserves the
  draft. **Загрузить сохранённые** explicitly reloads the stored version.
- **Настройки → Модули** enables modules and builds their forms from plugin
  schemas. Choose the Whisper model file there. **Профили распознавания** in the
  same settings tab chooses ASR, segmentation, language and buffering, and validates an optional JSON
  graph. Save and apply requires an idle host; a busy host can keep a saved
  draft for later application. Profiles and advanced operations are available
  before the first meeting; the meeting's **Ещё** menu also has shortcuts.
- **Расширенные команды** in module settings exposes the common operation catalog, including audio
  excerpt previews with draft settings and explicit preview save. It displays
  JSON contracts for advanced operations; there is no visual node editor or
  side-by-side preview screen yet.

Meeting analysis, segment postprocessing and LLM providers are separate modules.
Each can select a different configured provider instance. Save provider keys
through **Добавить ключ провайдера** in settings; ordinary module settings
store a credential reference. The operation JSON editor rejects secret input.
Analysis requires an explicit confirmation before contacting the configured
provider and incurring possible charges. Models and API keys are not bundled.

**Настройки → Оформление** switches between light, dark and system appearance.
The selection applies immediately and persists in `notetaker.ui.json` beside
the chosen host configuration. It does not change processing profiles or reload
the engine.

The meeting workspace has transcript, notes and saved-summary tabs. **Детали**
opens the selected segment's source and optional module panels; closing it keeps
the meeting, transcript selection and drafts. Keyboard shortcuts are Cmd/Ctrl+N
for a new meeting, Cmd/Ctrl+O for import, Cmd/Ctrl+K for search and Cmd/Ctrl+S for
saving the open notes.

Module panels render shared text, tables, time series, histograms and actions.
Annotations such as translations appear beneath their exact source revision.
Signal meters show measured levels, not estimated noise. Meter history is kept
in memory; it is empty after host reload or application restart. No diarization
module is included.

Settings lists configured module instances. To add another instance, open
**Настройки → Модули → Расширенные команды**, select `config.mutate` and supply, for example:

```json
{"operation":"addPlugin","id":"parakeet-ru","type":"parakeet"}
```

The instance then appears in settings with its model fields. Silero uses type
`silero-vad`. Set the model paths, save/apply, then select the instance in a
profile. `config.get` lists available plugin types. Additional LLM instances
use the same mechanism; adding an instance does not run inference.

## Run from source

Install the .NET SDK specified in `global.json`. Keep these repositories beside
each other:

```text
Sources/
  Sonatry.Core/
  Sonatry.Data/
  Sonatry.Net/
  Sonatry.Plugins/
  Sonatry.NoteTaker/
```

Build [Core](https://github.com/ToxaKZ/Sonatry.Core#build-and-verify) and [Data](https://github.com/ToxaKZ/Sonatry.Data#build-and-run) first. For live recording, also [build the macOS helper](https://github.com/ToxaKZ/Sonatry.Core/tree/HEAD/crates/audio-macos). For WAV import, omit the `--capture-helper` argument. Run the following commands from this repository.

```sh
export SONATRY_CORE_LIBRARY=/native/libsonatry_core.dylib
export SONATRY_DATA_LIBRARY=/native/libsonatry_data.dylib
dotnet restore Sonatry.NoteTaker.slnx --locked-mode
dotnet run --project src/Sonatry.NoteTaker -- \
  --config /state/notetaker/sonatry.json \
  --model /models/ggml-base.bin \
  --capture-helper '/native/Sonatry Capture.app/Contents/MacOS/Sonatry.Capture.MacOS'
```

Start with a separate configuration and archive for NoteTaker.
`--model` and `--capture-helper` only initialize a new configuration. Change existing settings in the UI.
Without `--config`, the application stores its configuration beneath
`LocalApplicationData/Sonatry/NoteTaker`. Recordings, credentials and configuration
belong outside the source checkout. The archive has one owner; do not open the
same configuration in the server and embedded application simultaneously.

Whisper uses a compatible local GGML model. Parakeet and Silero are optional
native modules with separate model settings. Their sherpa-onnx runtime is a
RID asset of the standard composition; model weights are supplied separately.
For development runs, configure an absolute capture-helper path. The macOS
bundle locates its included helper automatically unless a custom path is set.

## Build a local macOS application

On macOS with the matching .NET SDK and Xcode command-line tools, first collect
the notices from restored NuGet packages and the matching Rust sources/cache.
This reads Cargo metadata offline and does not rebuild the native libraries.
Python3 and a working Cargo installation are required for this collection step:

```sh
python3 scripts/collect-notices.py \
  --assets src/Sonatry.NoteTaker/obj/project.assets.json \
  --sources .. --output /builds/notetaker-notices --rid osx-arm64

./scripts/build-macos.sh \
  --output /builds/Sonatry.NoteTaker.app \
  --core /native/libsonatry_core.dylib \
  --data /native/libsonatry_data.dylib \
  --capture-helper '/native/Sonatry Capture.app' \
  --notices /builds/notetaker-notices \
  --rid osx-arm64

open -n /builds/Sonatry.NoteTaker.app --args \
  --config /state/notetaker/sonatry.json --model /models/ggml-base.bin
```

The output must be a new `.app` path. The script builds a self-contained,
ad-hoc signed local bundle with Core, Data and the capture helper; it includes
neither models nor user data. It needs no separately installed .NET runtime or
`SONATRY_*` overrides at launch. This is a local test bundle, not a notarized
public installer. macOS capture requires macOS 14.2 or newer and permission for
the selected sources.

## Tests

The Avalonia tests use the actual application and shared Host. Native E2E tests
require local Core/Data libraries, a compatible Whisper model and a public WAV
fixture. Use an isolated directory:

```sh
SONATRY_CORE_LIBRARY=/native/libsonatry_core.dylib \
SONATRY_DATA_LIBRARY=/native/libsonatry_data.dylib \
SONATRY_TEST_MODEL=/models/ggml-base.bin \
SONATRY_TEST_WAV=/fixtures/jfk.wav \
SONATRY_TEST_E2E_DIRECTORY=/test-state/notetaker/audio \
SONATRY_TEST_STATE_DIRECTORY=/test-state/notetaker/controls \
dotnet test tests/Sonatry.NoteTaker.Tests -c Release
```

The native file tests cover real Whisper, concurrent imports, notes and revision
conflicts, search navigation, playback excerpts, restart, shared operations and
preview saves. Capture UI tests use a synthetic helper with public audio and
real Core/ASR/Data; they do not record hardware. On macOS the playback lifecycle
test plays generated silence through `afplay`.

Hardware recording, real paid LLM calls, long calls, other operating systems
and GPU acceleration require separate validation.

## License

MIT. Third-party libraries and model weights retain their own licenses.
The collected texts and dependency inventory are included under
`Contents/Resources/licenses`. The inventory also records remaining release
gaps: the complete ONNX Runtime notice supplied by the sherpa runtime producer
still needs reconciliation before public redistribution. This local test
bundle has not been published or notarized.
