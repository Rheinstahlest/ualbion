# Mods without programming

A mod of this kind is a directory in `mods` with a file `extension.json`. It is shown in the menu **Mods**, can be switched on and off there
while the game runs, and brings its own page with options. It is always off at first.

```
mods/MyMod/extension.json       name, options, rules
mods/MyMod/texts/ENGLISH.txt    the texts, one file for each language
mods/MyMod/texts/GERMAN.txt
```

Two examples: `mods/CompanionTalk` (rules) and `mods/TomsDiary` (only texts). Copy one of them and change it.

## extension.json

```json
{
  "Title": "My mod",
  "Description": "One line for the menu",
  "Options": [
    { "Id": "Night", "Name": "Also at night" },
    { "Id": "Gold", "Name": "Gold", "Default": "Little", "Values": [ "Little", "Much" ] },
    { "Id": "Language", "Name": "Language", "Default": "Like the game", "Values": [ "Like the game", "@languages" ] }
  ],
  "Rules": [
    { "On": "map", "If": "M:Jirinaar & P:Rainer", "Once": 1001, "Do": [ "say Rainer: City", "modify_gold AddAmount 30" ] }
  ]
}
```

- **Options**: without `Values` an option is On / Off, without `Default` it is On. `@languages` stands for all text files of the mod.
- **On**: when the rule is looked at: `map` (a map was entered), `hour` or `minute` (of the clock of the game). It never runs during a scene, a conversation or a fight.
- **If**: the condition, see below. Without it the rule always runs.
- **Once**: a switch of the saved game that remembers that it has happened. The game itself doesn't use 600 - 1023. Take numbers that no other mod uses. Without it the rule runs every time.
- **Do**: one after the other.
  - `say City` shows the text `[City]`, `say Drirr: City` with the picture of Drirr. (Tom, Rainer, Drirr, Sira, Mellthas, Harriet, Joe, Khunag, Siobhan)
  - Every event of the game: `modify_gold AddAmount 30`, `modify_rations AddAmount 2`, `change_item Target.Leader Item.Torch AddAmount 1`,
    `switch Set Switch.1010`, `teleport Map.Jirinaar 56 17 Unchanged 255 0` ... The names are the ones in the scripts of the game and in the console (key ~).

## Conditions

| | |
|---|---|
| `501` | switch 501 is set |
| `T:225>=2` | ticker 225 is at least 2 |
| `P:Drirr` | Drirr is in the party |
| `I:Torch` | somebody has a torch |
| `M:Jirinaar`, `M:110` | the party is on this map |
| `H:22-4` | from 22 until 4 o'clock |
| `O:Night=On` | an option of the mod |
| `always` | |

`&` = and, `|` = or, `!` in front = not. `&` comes before `|`: `1&2|3` is "1 and 2, or 3".

## Texts

```
; A remark
[City] A title, only needed for a diary
The text. Several lines are put together.
> What Tom thinks about it (only in a diary, yellow)

[Farewell|P:Sira] This one if Sira is there
...
[Farewell] otherwise this one
...
```

The files are UTF-8. To translate a mod, copy a file, name it after the language and change the texts. If the language of the game is missing, the English texts are used.

## A diary

With `"IsDiary": true` the texts belong to the steps of the story: the names of the texts are the ids in `mods/Common/story.csv` (T1, H1 ...).
The key J shows all steps that are done. `[#1]` is the title of chapter 1, and `[Name]`, `[Back]`, `[Next]`, `[Close]`, `[Empty]`, `[New]` are the words of the window.
The options `Language`, `Thoughts`, `Sketches` and `Message` are known by the game. Only the first diary that is switched on is used. So Drirr could write one as well.

## Testing

Console: `reload_mods` reads the files again, `test_mod MyMod 0` runs the first rule without its conditions. Mistakes in events are shown in the log when the mods are read.
