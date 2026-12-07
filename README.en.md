# GlobalToneFX

[简体中文](README.md) · **English**

Bring the **equalizer / environment (reverb) / enhancement** effects that music players have inside their own UI to **Windows system-wide** — every application's audio passes through this chain before it reaches your output. Ships as a tray app that can start with Windows.

> **This project is not affiliated with, or endorsed by, any music software vendor.**
> What is bundled is a set of **effect parameters** (equalizer gain curves, reverb decay times, and
> similar numbers) — no vendor binaries, UI assets or audio content are included.
> The reverb is rendered from our own impulse responses and uses no third-party algorithm or code.

![UI languages](https://img.shields.io/badge/i18n-简体中文%20%7C%20English-2ea44f)

![Panel](docs/panel-en.png)

---

## What problem it solves

Effects in mainstream music players only apply **inside the player** — you get them while listening to music, but not while watching videos, gaming, or on voice chat.

Windows has no system-level equalizer of its own. The only way to process all audio at the system layer is to hook into the audio stack. This project uses **Equalizer APO** as the global engine:

```
audio from every app ──► [Equalizer APO global engine] ──► sound card / headphones
                              ▲
                              │ reads config + convolution IR
                     ┌────────┴─────────┐
                     │   GlobalToneFX    │  tray app: change params → rewrite config
                     └───────────────────┘
```

- **Equalizer** → 10 cascaded peaking filters, `Q = 1.41`
- **Environment** → custom FDN rendered offline into a convolution IR, loaded globally via `Convolution`
- **Enhancement** → presence shelf + ambience (reverb wet) + bass / treble shelves

## Which download

| Package | Size | Requires |
|---|---|---|
| `GlobalToneFX-*-win-x64-self-contained.exe` | **~108 MB** | **nothing** — double-click and run |
| `GlobalToneFX-*-win-x64-framework.zip` | **~112 KB** | [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0/runtime) |

Both are functionally identical; the only difference is whether the runtime is bundled. **Want zero hassle → take the big one. Want a small download → take the zip and install the runtime.**

> Grab the latest version from the [Releases](https://github.com/KannaLIFE/GlobalToneFX/releases) page.

## Install

### Step 1 — install Equalizer APO (admin, one time)

Download from the [official release page](https://sourceforge.net/projects/equalizerapo/) and install it. In the **Configurator** shown at the end, tick your **default playback device**, then reboot.

### Step 2 — hook this app's config in (admin, one time)

**Easiest way:** open the panel. It shows “Equalizer APO is not wired up yet” — click
**“Connect now (needs admin)”** and accept the UAC prompt. It writes the line for you.

To do it by hand, append one line to `C:\Program Files\EqualizerAPO\config\config.txt`:

```txt
Include: C:\Users\Public\Documents\GlobalToneFX\apo_live.txt
```

> The path must be **pure ASCII**. Equalizer APO fails to parse non-ASCII paths, so both the config
> and the IR live in `C:\Users\Public\Documents\GlobalToneFX\` (writable by all users, no admin needed).

### Step 3 — run

Double-click `GlobalToneFX.exe`; it stays in the tray. **The 23 equalizer presets and 10 environment
presets are built in**, so they are ready to use straight away.

| Action | Effect |
|---|---|
| Left-click the tray icon | open the control panel |
| Right-click the tray icon | control panel / start with Windows / language / exit |
| Close the panel window | hides to tray, does not exit |
| Change anything in the panel | applies immediately (writes the config, rebuilds the reverb IR) — there is no Apply button |

## Presets

The built-in 23 + 10 are fine for most people — you can skip this section entirely.

To switch to the set from your own client, click “Update from client…” at the top of the panel:

```powershell
GlobalToneFX.exe --extract-presets
```

> ⚠️ **You must open the player's sound-effects panel manually first** (the page where the equalizer
> sliders are visible). That panel is a separate sub-page of the client; the app cannot open it for
> you — it can only attach once you have it open.

On success it writes `C:\Users\Public\Documents\GlobalToneFX\presets_extracted.json`, which then takes
priority over the built-in set — delete that file to switch back. `--list-presets` shows which one is
in use.

If automatic extraction fails, fall back to manual mode — you click through the presets yourself and
the app just watches the parameter file:

```powershell
GlobalToneFX.exe --watch-presets 300
```

> What is bundled is **parameters** — ten gain values, decay times and similar numbers — not audio or
> UI assets, and not any vendor's program files. The reverb is rendered from our own impulse responses.

## Clipping

An equalizer lifts bands, and lifting them far enough pushes the signal past 0 dBFS — audible as
distortion. So on every apply, the app sweeps the **whole** filter chain (ten peaking bands plus the
low and high shelf) from 10 Hz to 22 kHz, takes the actual combined peak, and writes an equal negative
`Preamp` to cancel it. Whatever it lifts, it also pulls back by the same amount; the output never
crosses full scale.

The peak is recorded in the config next to the value — `Preamp: -10.61 dB` sits above
`# 链路峰值 +10.61 dB`. If those two disagree, the file was edited by hand.

## Reverb tone (3 bands)

Under the environment section there is a “Reverb tone (3 bands)” block, mirroring `rvb.tc` in the
client's data:

| Band | Shape | Frequency | Gain |
|---|---|---|---|
| Low shelf | LS | 80 Hz – 400 Hz | ±12 dB |
| Peak | PK | 500 Hz – 4 kHz | ±12 dB |
| High shelf | HS | 4 kHz – 16 kHz | ±12 dB |

It applies to the **wet reverb signal only** (the dry path passes through untouched), so it shapes the
reverb's colour without touching the source. Picking an environment preset resets it; once you move a
slider your value wins. A band at 0 dB is skipped entirely.

> In the ten built-in presets these three gains are **almost always negative** — the client's reverbs
> are dark on purpose: cut the low end to avoid mud, cut 2 kHz to remove the nasal band, cut the top to
> mimic air absorption. The one exception is “声乐板” (vocal plate) with +4 dB at 2 kHz.

## Language

The UI supports **简体中文 / English**, switchable live via tray → “语言 / Language”; the choice is
remembered.

Initial language: `--lang zh|en` > last choice > system UI language. **Command-line output is
currently Chinese only.**

Numbers in the generated config always use `.` as the decimal separator (`InvariantCulture` is
forced), so locales such as German or French never emit `-12,09` and break Equalizer APO's parser.

## Build from source

```powershell
.\publish.ps1              # self-contained single file, ~108 MB
.\publish.ps1 -Framework   # framework-dependent, ~112 KB
```

## Command line

```powershell
GlobalToneFX.exe --selftest             # self-test: filters, IR, clipping, locale, atomic writes
GlobalToneFX.exe --write-config         # generate config + IR
GlobalToneFX.exe --render-ir out.wav    # render the reverb IR only
GlobalToneFX.exe --measure-reverb       # measure reverb T30 (args: --measure-reverb 4.5 2)
GlobalToneFX.exe --list-presets         # show preset load state and contents
GlobalToneFX.exe --apo-status           # is APO installed, is it hooked up, where is the log
GlobalToneFX.exe --log [lines]          # print the log path and the last N lines (default 40)
GlobalToneFX.exe --uninstall [--purge]  # turn off autostart; --purge also deletes the data directory
GlobalToneFX.exe --extract-presets      # extract presets from the local client (--no-restore --no-launch --verbose)
GlobalToneFX.exe --watch-presets [sec]  # semi-automatic: watch the params file and record
GlobalToneFX.exe --dump-ncae [path]     # decode .ncae effect files
GlobalToneFX.exe --enable-autostart     # enable autostart
GlobalToneFX.exe --disable-autostart    # disable autostart
GlobalToneFX.exe --link-apo             # hook into Equalizer APO (admin)
GlobalToneFX.exe --unlink-apo           # remove the hook (admin)
GlobalToneFX.exe --lang zh|en           # force the UI language
```

## Custom presets

Tune the settings, then hit **“Save current as preset…”** at the bottom of the panel and give it a
name. It shows up in **both** the equalizer and the environment preset lists (the whole current set is
stored, so either list restores it).

It lives in `C:\Users\Public\Documents\GlobalToneFX\user_presets.json` and is listed alongside the
built-in set and anything you extracted from the client; the same name overwrites. Deleting that file
only drops your custom presets — nothing else changes.

## When something is wrong

Tray → **“Open log”** (or `--log`). A tray app has no console, so every exception (failed config write,
IR render error, APO not installed) only lands in
`C:\Users\Public\Documents\GlobalToneFX\app.log`; past 256 KB it rolls over to `app.old.log`.

## Uninstall

Tray → **“Uninstall / Unhook…”** does the whole thing in one go: removes the Include line from
`config.txt` (elevated), turns off start-with-Windows, and deletes the generated config / IR / custom
presets / log. Then just delete the exe.

Equalizer APO itself is a separate install and is untouched — remove it from Settings → Apps if you
no longer need it.

Command-line equivalent: `GlobalToneFX.exe --unlink-apo` (admin) plus
`GlobalToneFX.exe --uninstall --purge`.

## How close is the reverb (measured)

`--measure-reverb` measures T30 with Schroeder backward integration:

| Band | Target | Measured |
|---|---|---|
| 125 Hz | dtime | 0.98x |
| 500 Hz | dtime | 1.00x |
| 1 kHz | dtime | 1.00x |
| 2 kHz | dtime | 1.00x |
| 8 kHz | — | 0.84x (decays earlier by design, per hfdamping) |
| **mid-band mean** | **dtime** | **1.00x** |

At `dtime = 4.5`: `hfdamping = 0` → 1.01x, `= 2` → 1.00x, `= 5` → 0.99x, `= 8` → 0.98x.

Implementation notes:

- each delay line's feedback gain is computed from its **actual, rounded** length: `g = 10^(-3·T/T60)`
- the feedback matrix is a normalized Hadamard matrix (unitary, spectral radius 1)
- `hfdamping` is first read as “HF T60 relative to mid T60”, then the feedback low-pass coefficient is solved for
- `diffusion` uses a Schroeder allpass diffuser (unit magnitude — it does not affect decay time)
- `rshape` reshapes the delay-line length distribution, `density` controls the number of early-reflection taps

## How the enhancement maps

| Parameter | Implementation | Mapping |
|---|---|---|
| `presence` | 3 kHz high shelf | 0–10 → 0–6 dB |
| `ambience` | reverb wet gain | 0–4 → 0–2 dB |
| `stereoizer` | **not implemented** | needs an M/S matrix, not expressible in the APO config language |
| `sshaper` | **not implemented** | needs a dedicated transient algorithm |

> These coefficients are **engineering guesses, not reverse-engineered** — the parameter names and
> ranges come from the client's data, but a conversion like “5 means +3 dB” has no basis beyond
> sounding reasonable.

## Honest limits

1. **The reverb is a home-grown FDN approximation**, not the original algorithm. Parameters are complete and decay time matches, but it is not sample-for-sample identical.
2. **The semantics of `rshape` / `density` / `q` are inferred**, not reverse-engineered from the client; `q` is currently unused.
3. **Global processing requires Equalizer APO (admin)** — this app only generates config, it does not install a driver.
4. **WASAPI exclusive / ASIO / some games** bypass system APOs and will not be affected (a Windows mechanism).
5. Other audio drivers on the machine (Nahimic, Dolby, DTS, …) may stack or conflict — keep only one.
6. Preset auto-extraction depends on the client's UI and may break after an update; use `--watch-presets` as a fallback.

## Credits

The `.ncae` format parser (`--dump-ncae`) was based on **format and algorithm facts** found in the
following sources. The implementation here is independent: no text or code was copied or ported, so
it is not a derivative work of either.

- 洛璃, *[Reverse-engineering the NCAE audio-effect format](https://cialo.site/posts/ncae-reverse/)* — CC BY-NC-SA 4.0
- [AllenHeartcore/audioeffect-ncm](https://github.com/AllenHeartcore/audioeffect-ncm) — GPL-3.0
  (the open-source implementation listed at the end of that article; its code was not used here)

Global engine: [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) (GPL-2.0). This project
only generates the text config it reads — it does not contain, modify or redistribute Equalizer APO.

> These credits **do not change** the MIT license of this project's code.

## License

Code is MIT.

The bundled presets are **effect parameters** (ten gain values, decay times and similar numbers). They
contain no audio content, no UI assets and no vendor program files. The reverb is rendered from impulse
responses this project synthesises itself, and uses no third-party algorithm or code.
