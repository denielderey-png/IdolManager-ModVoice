# Mod Idol Voice (ModVoice) for Idol Manager

A small BepInEx plugin that lets **portrait mods ship their own idol voice lines**.
Made for the Workshop mod *Inori Yuzuriha & Mana Ouma (Unique)*, but works with any mod that follows the layout below.

让 Idol Manager 的立绘 mod 可以带自己的偶像语音（拖进房间、排练、被安排工作、受伤等）。
为创意工坊 mod《楪祈・樱满真名》制作，其他 mod 按下面的格式放文件也能用。

## Download / 下载

| Platform | File | Notes |
|---|---|---|
| macOS | [ModVoice_Mac.zip](ModVoice_Mac.zip) | BepInEx 5.4.23 + plugin, ready to copy. Needs a Steam launch option (see README inside). |
| Windows | [ModVoice_Windows.zip](ModVoice_Windows.zip) | Plugin only — install BepInEx 5 x64 first. Untested on Windows. |

Each zip contains a bilingual install guide (`安装说明 README.txt`).
每个压缩包里都有中英文安装说明。

## Without the plugin / 不装插件会怎样

The mod still works: portraits, stats, the story and (on Windows) voiced story/event lines.
Only the everyday voice lines need the plugin; on macOS the story/event voices need it too.

## For mod authors / 给 mod 作者

- `Textures/IdolPortraits/<body_id>/params.json`: add `"vo_default": "Idol<body_id>"`
- Put wav files (16-bit PCM) at `Voice/<body_id>/<ID>.wav`, e.g. `Voice/8801/001_Joy1.wav`
  (IDs: `001_Joy1`…`004_Joy4`, `026_Question1`…, `032_Shocked1`…, `041_Calling4`, `042_Calling5`, `049_Affirmation1`…, `055_Love1`…, `058_Hate1`…, `061_Injured1`, …)
- Missing IDs fall back to a line of the same mood; `001_Joy1~b.wav` adds an alternative take (picked at random).
- `Audio/Sounds/<name>.wav` used by event effects `{"target":"audio","parameter":"custom_sound"}` also play on macOS
  when the event additionally has `{"target":"audio","parameter":"sound","formula":"<name>"}`.

Debug log: `<game>/BepInEx/modvoice_debug.txt`.

Source: [src/ModVoice.cs](src/ModVoice.cs). BepInEx: https://github.com/BepInEx/BepInEx (LGPL-2.1).
