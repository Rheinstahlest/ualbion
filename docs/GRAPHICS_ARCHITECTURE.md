# UAlbion: how the graphics options work

As of 26 December 2026. Written from the source code, for an outside review.
Everything below is optional and off by default. With all options off the picture is drawn as before.

## 1. Order of the passes

1. **2D light** (only with "New light"): scene, shrink, cascades, field, show. Runs before the frame is drawn.
2. **World**: tiles, sprites, 3D dungeon, sky. With effects it goes into its own picture, at 1x or 2x size ("Fine picture").
3. **Glow** (only with "Bloom"): bright parts, blurred to the sides, blurred up and down. Three small passes at a quarter of the width and height.
4. **Effects**: `FullscreenQuadSF.frag` puts light, mirror, smoke, mist, rain, dust, bloom and mood over the world.
5. **Windows and text** are drawn after that, so the effects never touch them.
6. **Composite**: gamma and the optional 1995 monitor.

Order inside the effects pass: heat haze, light, water mirror, smoke, mist, rain, dust or fireflies, bloom, mood, monitor, gamma.

`PostEffectManager.cs` collects the settings for the shaders. The options are in `GameVars.cs`, the menu in `ExtrasOptions.cs`.
The alpha channel of the world picture carries a mark: 244/255 = figure, 250/255 = water that mirrors, 247/255 = shallow water in the houses, there only the light breaks.
Everything that is laid over the picture (shadows of clouds, glowing plants) leaves the alpha channel alone, see `OverlayBlend.cs`. Before, its faint edges had just the value for water, so the ground was mirrored there.

## 2. 2D light

Files: `LightFieldRenderer.cs`, `LightScene2D.cs`, `MapLights2D.cs`, `Light*.glsl/.frag`.

### Grid
- 8 x 8 cells per tile, so one cell is 2 x 2 original pixels.
- The window is the visible part plus 5 tiles on every side, at most 64 x 48 tiles.
- All calculated pictures are RGBA16F.

### Passes
| Pass | What it does |
|---|---|
| Scene | Emission and density (sigma) per cell and colour, plus people as round blockers, plus the light thrown back from the last frame |
| Shrink | The same at half the size, 4 times |
| Cascades | 5 levels, from far to near. 4 directions at level 0, four times as many per level. They reach 1, 5, 21, 85 and 341 cells |
| Field | Fires and lamps directly, with a shadow ray per light (at most 64 lights, 32 people), plus the cascades |
| Show | Upper half: light. Lower half: its direction. Walls get the light of the ground in front of their foot |

- Absorption is Beer-Lambert, separate for red, green and blue.
- At level 0 and 1 the rays end exactly where those of the next probes begin, against leaks at thin walls.
- Rays use fixed steps of at most one cell. This is not a DDA, so a ray can miss a cell that it only cuts at a corner.

### Light thrown back
- One round per frame. Cells with a density above 0.02 give back the last frame's light, times their own colour, times `Bounce` (0.95).
- **Colour per cell** (2 x 2 pixels), made once per map from the graphics (`LightScene2D.GetAlbedo`):
  flames and painted glow are left out; dark cells are lifted towards the 80th percentile of their tile, against painted shadows;
  45 % of the saturation is kept; brightness to the power of 0.2, because the graphics are painted very dark; at most 0.89 per colour.
- So at most 85 % of the light come back. On map 311 about 0.72, 0.54, 0.53 before `Bounce`.
- Simulated on map 311: less than 0.1 % is missing after 10 frames. The total light lies between the older colourless 0.6 and 0.8.
  The difference is subtle there: red near beds and wood, neutral at stone.

### Densities per cell
Walls 0.9, low furniture 0.22, edge of a fireplace 0.02, air 0.0015. Leaves let green through, water loses red first.

### What gives off light
- **Fires** are recognised by their animation: enough changing pixels with hot colours. Colour (255, 135, 35), radius 8 tiles, slight flicker.
- **Lamps of the Toronto**, flowers and Iskai channels are listed by tileset and image number in the code.
- **Material table** `mods/Common/materials.csv`: everything that can't be recognised by its picture. Key: tileset and image number, optionally a map.
  Columns: light colour, strength, radius, flicker, density for red, green and blue. An empty cell keeps the automatic value, strength 0 switches a light off.
  It is read again for every map and when the light is switched (key L with "Compare light"). Works with Excel (`;` and decimal comma).
  So far it holds the 8 candle images of tileset 6 (Kenget Kamulos). They have too few hot pixels to be recognised.
- Lights outside the window are dropped, the others are sorted by distance, so the limit of 64 keeps the nearest.
  Highest number in the largest window on maps 310 to 313, with candles: 47.

### From light to picture (`Tone` and `PutLight`)
- `bright = 1 - exp(-1.4 * peak)` blends from the colour of the darkness to the colour of the light. The result multiplies the picture.
- On top comes a small additive glow in the air, controlled by the slider "Light in the air".

| Value | Before | Now | Why |
|---|---|---|---|
| Colour of unlit places | 0.54, 0.57, 0.63 | 0.38, 0.40, 0.46 | Weak reflected light was lost in the bright base |
| Colour of the light on surfaces | 30 % | 50 % | Fires looked almost white |
| Glow in the air | 0.30 x inAir | 0.60 x inAir squared | Stronger at the flame, weaker far away |
| Bounce | 0.6, no colour | 0.95 x colour of the cell | Coloured light behind corners |

The four new values were checked with the real shaders and map data in a software renderer, not yet in the running game.

### Colour space
All pictures of the world, the swapchain included, are plain UNorm without sRGB conversion. The palette colours are used as they are.
So `Tone` multiplies display values: 0.40 is 40 % of the display value (about 13 % linear light), not 66 %.

### Older light (fallback)
- "Soft shadows (2D)" without "New light": the same idea on the processor, 4 x 4 cells per tile, 10 rounds after every change.
- "Lamps and fires" alone: precalculated pictures with 4 pixels per tile.
- If the graphics card can't create the new light, the error is logged and the older light takes over.
- The older light put up to 34 % of pure fire colour over the picture. This was the orange veil, and also the warmth.

### Not there yet
Refraction and index of refraction, light through crystal, reflections of the light itself, separate god rays, the same light map in 3D.

## 3. What the original did
- Kenget Kamulos (2D, map 311) has light mode 0, which means always fully lit.
- The warm light around the fires in the niches is painted into the tiles. The flames are animated tiles.
- Light level exists in the 3D dungeons (light mode 1): the larger value of the light spell and the carried light items, +25 for an Iskai leader. Distance then darkens the picture in 64 steps.
- No spreading light, shadows or reflected light for 2D fires was found in the notes or the map data.

## 4. Sharper graphics
- **More pixels, 2x to 4x** (`PixelScaler.cs`): xBR rules on the processor when textures are loaded. It creates no new colours, so palette animation goes on.
- **Sharp and soft blend** (`XSoftMix`): little contrast between neighbours means a surface and gets soft transitions. Much contrast means an outline and stays sharp. Figures use a lower limit than tiles.
  Not in 3D: close to a wall the soft transitions were up to 40 screen pixels wide, so everything got blurred.
- **Rounded pixels**: a cheaper way without larger textures.
- **Fine picture**: the world is drawn at twice the size in both directions.
- **Fine structure**: small noise on the surfaces.

## 5. Relief and depth
- **2D relief**: brightness counts as height. The direction from the light map decides which side is brighter. Grey, bright pixels also shine like metal.
- **3D heights** are compared with the average brightness of the tile (16 samples): clearly darker = joint, brighter = hardly higher, because bright lines are mostly painted light on an edge.
- **3D relief**: slope of the brightness, lit by the torch or from a fixed direction.
- **3D real depth**: parallax with 14 steps. Dark parts lie deeper. It fades out in the distance and at edges.
- **3D materials**: guessed from the colour. Grey is stone or metal, green is plants, brown is wood.

## 6. Water, weather and air
- **2D water**: waves that slow down and turn near the shore, foam, currents in rivers, mirrored banks. In houses the water stands still and has no mirror, standing waves move the ground below it a little (`ShallowShift`). Drawn in the pixel grid of the original.
- **Waves in the houses** (`WaterSimulation.cs`, `WaterWaves2D.cs`): the wave equation on cells of 2 x 2 pixels, 60 steps per second on the processor, only where water is. Deep water has faster waves, edges throw them back, gates let little through. The current is found by searching the way of the water from the fountain through channels, below gates, bridges and walls. Steps beside the water, the inflow and stones in the current make waves. `WaterFieldTexture.cs` sends slope and current to `FullscreenQuadSF.frag`, on flat maps in the place of the depth (`uDepth`, `uDepthInfo.z` = 1).
- **3D water**: the original only has a flat picture, so the ground is invented. The line of sight breaks at the surface and goes on to a ground of stones with light nets. Water swallows red first. Sky reflection by viewing angle, sparkles. What is water is decided by the day colours.
- **3D mirror** (`Mirror3D`): follows the mirrored ray through the depth of the picture, 28 steps and 6 to find the exact place. Only finds what is on the screen.
- **2D mirror**: searches upwards from the water for the bank, at most 72 steps. What is mirrored gets the 2D light of the place where it stands, the water itself the light of the water.
- **Rain**: three layers. Whether it rains depends only on the date, so it is the same after loading.
- **Dust**: grains tied to the map (2D) or to a 3D grid with 16 steps per ray, so they stay in place when the camera moves. The 2D light brightens them.
  In 3D they are compared with the depth of the world picture (`WorldFramebuffer.cs`), so nothing floats behind or in front of a wall by mistake.
- **Mist, smoke, heat haze, fireflies, bloom, colour mood**: all in the effects pass, only the glow is prepared before.
- **Glow**: before 28 samples per pixel, each with its own look at the light. Now three small passes. In a software renderer the whole effects pass took 57 instead of 457 ms on map 311, and the picture differs by 0.3 of 255 on average. Not yet measured on a graphics card.
- There are no separate god rays. What looks like it is the glow in the air.

## 7. Light in 3D
**Drawing order:** solid tiles from near to far, see-through ones after them from far to near (`EtmWindow.cs`), each tile once. The pixel shader
doesn't write its own depth, so hidden walls are skipped before they are calculated. The special depths (floors behind everything, backs of
walls a little further away) are made in the vertex shader. `depth_greater` is no way out: Direct3D rejects it here (error X8000).
Before, the whole map was drawn twice, and every hidden wall was calculated completely.

Separate from the 2D light. Lamps are calculated for the corners of the tiles, the torch depends on distance and angle. Options for corner shadows, figure shadows and lowest brightness.
**The 3D parts of Kenget Kamulos therefore don't use anything from section 2.**

The new 2D light is only for maps with large figures. Maps outside (small figures) only have glowing plants, lamps, day and night.

## 8. Measuring
- Option "Compare light": **L** switches between new and older light, **K** goes to the next test place.
- The time is wall-clock time with a wait for the graphics card after every part, not a GPU timestamp query. It includes some waiting. Measuring also slows the whole picture down.
- Reported by the user: below about 0.4 ms. Graphics card, window size and place are not recorded.

## 9. Questions for the review
Answered by the review: colour in the reflected light (done), no extra rounds, light the mirrored place before it is mirrored (done), 4 x 4 cells per tile in 3D.

1. Would 8 directions at level 0 visibly improve the shadows of furniture? The fires already have their own exact shadow rays.
2. Is a DDA worth it against missed corners? Light would only slip through where cells touch at a corner.

## 10. Checking shaders without the game
The game compiles with `GlslCompileOptions(debug: true)`, then to HLSL, then with `D3DCompile` (`ps_5_0`, optimisation level 3).
Only this whole way shows all errors. A test with `debug: false` accepted a shader that the game rejected.
