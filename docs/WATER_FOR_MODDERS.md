# Water: how it works and what mods can do with it

State: 28 December 2026. Everything here is an option and off by default ("Living water" and "Mirrors in the water", both have to be on for the simulation).
**Data** = can be changed in files of a mod today. **Code** = needs a change in C# or in a shader. **Idea** = possible, but nobody has built it.

## 1. The three layers
| Layer | Where | What it does |
|---|---|---|
| Which pixel is water? | `WaterMap.cs` (numbers of the images), `IsShallowColor` in `TilesSF.frag`, the same rule in `WaterWaves2D.cs` | A tile has to be in the list, then every pixel is checked by its colour |
| How does it move? | `WaterSimulation.cs` | Waves and current on cells of 2 x 2 pixels, 60 steps per second, on the processor |
| How does it look? | `FullscreenQuadSF.frag` (`ShallowWater`, `Overflow`, `FloodLevel`) | Refraction, depth, light net, mirrored edge, glitter, water running over an edge |

They are independent. The look can change without touching the waves, and other things could use the waves.

## 2. The simulation in one paragraph
Every water cell has a height and a speed. A cell that is lower than its neighbours is pulled up, a higher one is pulled down (wave equation).
Deep water has faster waves, edges throw waves back, all waves get weaker with time. Then the current carries everything a little further.
The current isn't painted: the program searches the way of the water from the spring through all channels, also below bridges, gates and walls.
Measured: about 0.1 to 0.2 ms per step for a whole house with 9,000 water cells.

## 3. What can be adjusted (Code, `WaterSimulation.cs`)
| Name | Now | Effect of a larger value |
|---|---|---|
| `ShallowSpeed`, `DeepSpeed` | 0.012, 0.040 | Faster waves. Must stay below 0.5, otherwise the calculation explodes |
| `DeepWater` | 9 cells | It takes longer from the edge until the water counts as deep |
| `ChannelCurrent`, `BasinCurrent` | 0.055, 0.008 | Faster current |
| `_damping` | 0.9925, gate 0.97 | Closer to 1: waves live longer |
| factor for gates | 0.4 | Gates let more through |
| pump, inflow, stones, falling drops | in `Step` | More unrest. The water gets nervous quickly |

In the shader: `FloodLevel` (13 pixels, 0 = only the painted water) is the water level of the big fountain. The colour of deep water is the
last `vec3` in the line with `depth);` in `ShallowWater`. The strength of the refraction is the factor before `surface.xy`.

## 4. What the simulation offers
- `Disturb(position, strength, reach)`: something touches the water. Today: steps of the party and of other people.
- `IsWater(x, y)` and `GetCurrent(x, y)`: is there water, and where does it flow?
- `Pixels`: slope and current for shaders.
- The class knows nothing about the game, so it can be tested alone.

## 5. What a mod could do
| Wish | Status |
|---|---|
| Water on own maps with the Iskai tiles | Data: use the images of the channels and basins, the rest happens by itself |
| Water with own images | Code: add their numbers in `WaterMap.cs`. Better would be a table like `materials.csv` (Idea) |
| Close a gate, the channel behind it falls dry | Idea. The original has painted dry channels (images 586 to 597, 610 to 621), but never uses them |
| Raise or lower a water level by a switch | Idea. The look is there (`FloodLevel`), it only needs a value per map instead of a fixed number |
| Things that float with the current | Idea: read `GetCurrent` |
| Footprints of an invisible being in the water | Idea: `Disturb` without a figure |
| A magic spell or a stone makes waves | Idea: `Disturb` from an event |
| Poisoned, glowing or hot water | Idea: colour per map or per basin |
| Lava with the same waves | Idea: slower, stronger damping, other colours |

## 6. Limits
- The height is only a wave on the surface. Water can't run over a floor or fill a room.
- Changes of the map while playing (icon changes) aren't noticed, the water is measured when the map is entered.
- Only the houses with the tileset `Indoors`. Rivers and the sea outside still have calculated patterns, the 3D cities too.
- The depth is estimated from the distance to the edge, the original doesn't contain it.

## 7. What the original says about it
A plant in the fountain pumps the water up. The channels run through the house like brooks. Gates are called water barriers.
Waste water goes through pipes into a basin, where plants clean it, and then below the ground back to the river.
(Texts of the maps with these houses, for example map 111, and conversations in `EVNTTXT`.)
