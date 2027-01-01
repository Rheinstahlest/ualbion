#include "TilesSF.h.frag"
#include "CommonResources.glsl"

vec4 Pal(float color, bool opaque)
{
	const float palHeight = textureSize(sampler2D(uDayPalette, uPaletteSampler), 0).y; //! const float palHeight = 1;
	const vec2 uv = PaletteUv(color, uPaletteFrame, palHeight);
	const vec4   day = textureGrad(sampler2D(uDayPalette, uPaletteSampler), uv, vec2(0), vec2(0)); //! vec4 day = vec4(0);
	const vec4 night = textureGrad(sampler2D(uNightPalette, uPaletteSampler), uv, vec2(0), vec2(0)); //! vec4 night = vec4(0);

	return (opaque && color == 0)
		? vec4(0, 0, 0, 1.0f)
		: mix(day, night, uPaletteBlend);
}

vec4 SampleRegion(uint regionIndex, vec2 tileUv, vec2 deltaX, vec2 deltaY, bool opaque)
{
	const GpuTextureRegion region = Regions[regionIndex];
	const vec3 uvw = vec3(region.Offset.xy + tileUv, region.Offset.z);

    vec4 color = 
		(flag(uTilesetFlags, TSF_USE_ARRAY))
		? textureGrad(sampler2DArray(uTileArray, uTileSampler), uvw, deltaX, deltaY) //! ? vec4(1.0f)
		: textureGrad(sampler2D(uTile, uTileSampler), uvw.xy, deltaX, deltaY); //! : vec4(1.0f);

    if (flag(uTilesetFlags, TSF_USE_PALETTE))
        color = Pal(color[0], opaque);

	return color;
}

bool gIsStill = false; // Only the first picture, see main

uint GetFrame(uint tileFlags, uint tileFrames, uint tilePalFrames)
{
	if (gIsStill) return 0U;
	const uint frame = 
		flag(tileFlags, TF_BOUNCY)
			? Oscillate(uFrame, tileFrames) 
			: Cycle(uFrame, tileFrames);

	return frame * tilePalFrames + (uPaletteFrame % tilePalFrames);
}

vec4 DrawSitState(vec2 tileUv, uint flags, bool isUnderlay)
{
	const vec2 pos = fract(iTilePosition);
	const float y = isUnderlay ? 0.7 : 0.8;
	float t = 1.0;

	if (flag(flags, TF_SIT_MASK))
	{
		t *= step(0.03, pos.y) - step(0.97, pos.y);
		t *= step(0.03, pos.x) - step(0.97, pos.x);
	}

	if (flag(flags, TF_SIT8))
		t *= 1.0-FilledRect(pos, 0.2, y, 0.3, y+0.1);
	if (flag(flags, TF_SIT4))
		t *= 1.0-FilledRect(pos, 0.4, y, 0.5, y+0.1);
	if (flag(flags, TF_SIT2))
		t *= 1.0-FilledRect(pos, 0.6, y, 0.7, y+0.1);
	if (flag(flags, TF_SIT1))
		t *= 1.0-FilledRect(pos, 0.8, y, 0.9, y+0.1);

	vec4 color = (1-t) * (isUnderlay ? vec4(1.0, 0.2, 0., 1.) : vec4(0.2, 1.0, 0., 1.));
	return color;
}

vec4 DrawCollision(vec2 tileUv, uint flags, bool isUnderlay)
{
	const vec2 pos = fract(iTilePosition);
	const float tl = isUnderlay ? 0.1 : 0.15;
	const float br = isUnderlay ? 0.9 : 0.85;
	const float width = 0.03;
	float t = 1.0;

	// This is for overlay tiles that force a normally impassable underlay to allow movement
	bool isOverride = !isUnderlay && !flag(flags, (TF_USE_UNDERLAY_FLAGS | TF_SOLID));

	if (flag(flags, TF_COLL_TOP))
		t *= 1.0-FilledRect(pos, tl, tl, br, tl+width);

	if (flag(flags, TF_COLL_BOTTOM))
		t *= 1.0-FilledRect(pos, tl, br, br, br+width);

	if (flag(flags, TF_COLL_LEFT))
		t *= 1.0-FilledRect(pos, tl, tl, tl+width, br);

	if (flag(flags, TF_COLL_RIGHT))
		t *= 1.0-FilledRect(pos, br-width, tl, br, br);

	if (flag(flags, TF_SOLID) || isOverride)
		t *= 1.0-FilledRect(pos, tl+.03, tl+.03, br-.03, br-.03);

	vec3 layerColor = isUnderlay 
		? vec3(1.0) 
		: (isOverride ? vec3(0.) : vec3(0.9, 0.55, 0.));

	vec4 color = (1-t) * vec4(layerColor, 1.);
	return color;
}

vec4 DrawMisc(vec2 tileUv, uint flags, bool isUnderlay)
{
	const vec2 pos = fract(iTilePosition);
	float t = 1.0;
	const float w = 0.2;

	if (flag(flags, TF_DEBUG_DOT))
		t *= 1.0 - EmptyRect(pos, 1-w, 1-w, 1, 1, 0.05);

	if (flag(flags, TF_UNK12))
		t *= 1.0 - EmptyRect(pos, 1-w, 0, 1, w, 0.05);

	if (flag(flags, TF_UNK18))
		t *= 1.0 - EmptyRect(pos, 0, 0, w, w, 0.05);

	if (flag(flags, (TF_TYPE_MASK & ~TF_TYPE1)))
	{
		t *= step(0.03, pos.y) - step(0.97, pos.y);
		t *= step(0.03, pos.x) - step(0.97, pos.x);
	}

	const float y = isUnderlay ? 0.3 : 0.4;
	if (flag(flags, TF_TYPE4))
		t *= 1.0-FilledRect(pos, 0.4, y, 0.5, y+0.1);
	if (flag(flags, TF_TYPE2))
		t *= 1.0-FilledRect(pos, 0.6, y, 0.7, y+0.1);
//	if (flag(flags, TF_TYPE1))
//		t *= 1.0-FilledRect(pos, 0.8, y, 0.9, y+0.1);

	vec4 color = (1-t) * (isUnderlay ? vec4(0.9, 0.2, 0.2, 1.) : vec4(1.0));
	return color;
}

vec4 GetLayer(uint tileIndex, vec2 tileUv, vec2 deltaX, vec2 deltaY, bool opaque)
{
	const GpuTileData tile = Tiles[tileIndex];
	const uint frameOffset = GetFrame(tile.Flags, tile.FrameCount, tile.PalFrames);
	const uint dayIndex    = tile.DayImage + frameOffset;
	const uint nightIndex  = tile.NightImage + frameOffset;

	vec4 color = SampleRegion(dayIndex, tileUv, deltaX, deltaY, opaque);
	color = ((uLayerFlags & TLF_DRAW_DEBUG) == 0 && flag(tile.Flags, TF_NO_DRAW))
		? vec4(0)
		: color;

	if (flag(uTilesetFlags, TSF_USE_BLEND))
	{
		const float nightBlend = (dayIndex != nightIndex && nightIndex != 0) ? uPaletteBlend : 0;
		const vec4 nightSample = SampleRegion(nightIndex, tileUv, deltaX, deltaY, opaque);
		color = mix(color, nightSample, nightBlend);
	}

	if (flag(uLayerFlags, TLF_DRAW_COLLISION))
	{
		const vec4 diagColor  = DrawCollision(tileUv, tile.Flags, opaque);
		color = mix(color, diagColor, diagColor.w > 0 ? 1.0f : 0.0f);
	}

	if (flag(uLayerFlags, TLF_DRAW_SIT_STATE))
	{
		const vec4 diagColor  = DrawSitState(tileUv, tile.Flags, opaque);
		color = mix(color, diagColor, diagColor.w > 0 ? 1.0f : 0.0f);
	}

	if (flag(uLayerFlags, TLF_DRAW_MISC))
	{
		const vec4 diagColor  = DrawMisc(tileUv, tile.Flags, opaque);
		color = mix(color, diagColor, diagColor.w > 0 ? 1.0f : 0.0f);
	}

	if (flag(uLayerFlags, TLF_DRAW_ZONES))
	{
	}

	return tileIndex == 0
		? vec4(0)
		: color;
}

void ClampTileUV(inout vec2 tileUv)
{
    const vec2 texSize = 
		(flag(uTilesetFlags, TSF_USE_ARRAY))
		? textureSize(sampler2DArray(uTileArray, uTileSampler), 0).xy //! ? vec2(1.0f)
		: textureSize(sampler2D(uTile, uTileSampler), 0).xy; //! : vec2(1.0f);

	const vec2 oneTexel = 1 / texSize;
	const vec4 uvClamp = vec4(
		oneTexel / 2,
		uTileUvSize - oneTexel);
	tileUv = vec2(clamp(tileUv.x, uvClamp.x, uvClamp.z), clamp(tileUv.y, uvClamp.y, uvClamp.w));
}

// Optional: water reflects its banks and the light of the sky. All positions are in tiles.
const float WaterPixel = 1.0f / 16.0f;
const int WaterSearchSteps = 14;
const float WaterSearchStep = 3.0f * WaterPixel;

vec4 SampleMapTile(uint tileId, vec2 position, bool dayOnly)
{
	const GpuTileData tile = Tiles[tileId];
	vec2 tileUv = fract(position) * uTileUvSize;
	ClampTileUV(tileUv);
	const uint image = tile.DayImage + GetFrame(tile.Flags, tile.FrameCount, tile.PalFrames);
	const GpuTextureRegion region = Regions[image];
	const vec3 uvw = vec3(region.Offset.xy + tileUv, region.Offset.z);

	vec4 color = flag(uTilesetFlags, TSF_USE_ARRAY)
		? textureGrad(sampler2DArray(uTileArray, uTileSampler), uvw, vec2(0), vec2(0)) //! ? vec4(1.0f)
		: textureGrad(sampler2D(uTile, uTileSampler), uvw.xy, vec2(0), vec2(0)); //! : vec4(1.0f);

	if (flag(uTilesetFlags, TSF_USE_PALETTE))
	{
		const float palHeight = textureSize(sampler2D(uDayPalette, uPaletteSampler), 0).y; //! const float palHeight = 1;
		const vec2 uv = PaletteUv(color[0], uPaletteFrame, palHeight);
		const vec4 day = textureGrad(sampler2D(uDayPalette, uPaletteSampler), uv, vec2(0), vec2(0)); //! vec4 day = vec4(0);
		const vec4 night = textureGrad(sampler2D(uNightPalette, uPaletteSampler), uv, vec2(0), vec2(0)); //! vec4 night = vec4(0);
		color = mix(day, night, dayOnly ? 0.0f : uPaletteBlend);
	}

	return (tileId == 0 || flag(tile.Flags, TF_NO_DRAW)) ? vec4(0) : color;
}

uint GetMapTile(vec2 position)
{
	const vec2 limit = vec2(uMapWidth, uMapHeight) - 1.0f;
	const uvec2 pos = uvec2(clamp(floor(position), vec2(0), limit));
	return Map[pos.y * uMapWidth + pos.x].Tile;
}

// With shining water the tile numbers share their 16 bits with the kind of water, see WaterMap.cs
uint GetTileId(uint combined, int offset)
{
	const uint id = bitfieldExtract(combined, offset, 16);
	return (flag(uLayerFlags, TLF_SHINING_WATER | TLF_INDOOR_WATER) && id != 0xffffU) ? (id & 0xfffU) : id;
}

uint GetWaterKind(vec2 position)
{
	const uint combined = GetMapTile(position);
	return bitfieldExtract(combined, 12, 4) | (bitfieldExtract(combined, 28, 4) << 4);
}

// The water of the maps outside consists of a few dark blue colours that nothing else on the ground has
bool IsWater(vec2 position)
{
	const uint combined = GetMapTile(position);
	const vec4 overlay = SampleMapTile(GetTileId(combined, 16), position, true);
	const vec4 underlay = SampleMapTile(GetTileId(combined, 0), position, true);
	return overlay.w <= 0.5f
		&& underlay.b > underlay.g
		&& underlay.b - underlay.r > 0.12f
		&& underlay.r < 0.12f;
}

vec3 SampleGround(vec2 position)
{
	const uint combined = GetMapTile(position);
	const vec4 underlay = SampleMapTile(GetTileId(combined, 0), position, false);
	const vec4 overlay = SampleMapTile(GetTileId(combined, 16), position, false);
	return overlay.w > 0.5f ? overlay.xyz : underlay.xyz;
}

float Hash(vec2 cell)
{
	uvec2 p = uvec2(ivec2(cell)) * uvec2(1597334677U, 3812015801U);
	uint n = (p.x ^ p.y) * 1597334677U;
	n ^= n >> 15;
	return float((n * 2246822519U) >> 8) / 16777215.0f;
}

float Noise(vec2 p)
{
	const vec2 cell = floor(p);
	vec2 t = p - cell;
	t = t * t * (3.0f - 2.0f * t);
	return mix(
		mix(Hash(cell), Hash(cell + vec2(1, 0)), t.x),
		mix(Hash(cell + vec2(0, 1)), Hash(cell + vec2(1, 1)), t.x), t.y);
}

// Distance to the edges between randomly placed cells, for the net of foam behind breaking waves
float GetCellEdge(vec2 p)
{
	const vec2 cell = floor(p);
	float nearest = 8.0f, second = 8.0f;
	for (int i = 0; i < 9; i++)
	{
		const vec2 other = cell + vec2(float(uint(i) % 3U) - 1.0f, float(uint(i) / 3U) - 1.0f);
		const vec2 point = other + 0.15f + 0.7f * vec2(Hash(other), Hash(other + 57.0f));
		const float distance = length(point - p);
		second = distance < nearest ? nearest : min(second, distance);
		nearest = min(nearest, distance);
	}

	return second - nearest;
}

struct Wave
{
	float Height;   // 0 = trough, 1 = crest
	float Front;    // 1 on the steep side that looks ahead
	float Behind;   // Distance to the crest in tiles, on the flat side behind it
	float Strength; // Every crest has its own beginnings and ends
};

// Waves keep their rhythm, but the shallow water slows them down. So they get shorter near the shore, and the part of a crest
// that arrives first waits for the rest: the crest turns until it runs along the shore.
// wind = waves per tile over deep water, slope = direction in which the distance to the shore grows
Wave GetWave(vec2 position, vec2 wind, float turn, float shore, vec2 slope, float rhythm, float seed)
{
	const float steep = 0.80f; // The slow rise takes 80 % of a wave, then come the crest and a steep fall
	const float shallow = exp(-shore / 3.0f);
	const float bend = 0.9f * Noise(position * 0.11f + seed); // Real crests are never quite straight
	const float cycles = dot(position, wind) + 3.0f * turn * shallow - rhythm * uTime + bend;
	const float change = length(wind - turn * shallow * slope); // Waves per tile at this place
	const float density = max(0.12f, change);
	const float phase = fract(cycles);

	Wave wave;
	wave.Strength = smoothstep(0.36f, 0.66f, Noise(position * 0.34f + floor(cycles) * vec2(7.31f, 3.17f) + seed))
		* smoothstep(0.7f, 1.3f, 0.3f + change / max(0.01f, length(wind))); // Where wind and shore work against each other it's calm
	wave.Front = phase > steep ? 1.0f : 0.0f;
	const float x = phase > steep ? (1.0f - phase) / (1.0f - steep) : phase / steep;
	wave.Height = x * x * wave.Strength;
	wave.Behind = phase > steep ? 99.0f : (steep - phase) / density;
	return wave;
}

// Noise that is drawn out along the current and drifts with it. Two layers take turns, so nobody sees them start over.
float GetCurrent(vec2 position, vec2 flow)
{
	const float strength = length(flow);
	const vec2 direction = strength > 0.01f ? flow / strength : vec2(0.0f);
	float result = 0.0f;
	for (int layer = 0; layer < 2; layer++)
	{
		const float age = fract(0.45f * uTime + 0.5f * float(layer));
		const vec2 start = position - flow * (age - 0.5f) * 3.2f;
		float line = 0.0f;
		for (int i = -3; i <= 3; i++)
			line += Noise((start + direction * float(i) * 0.24f) * 6.0f + 31.7f * float(layer));
		result += (1.0f - abs(2.0f * age - 1.0f)) * line / 7.0f;
	}

	return result;
}

vec3 ShineWater(vec3 color, vec2 tilePosition)
{
	// Work with the pixels of the original graphics, so that the effect looks like a part of them
	const vec2 position = (floor(tilePosition / WaterPixel) + 0.5f) * WaterPixel;

	// What kind of water is it? Blend between the middles of the four nearest tiles
	const vec2 corner = floor(position - 0.5f);
	const vec2 t = position - 0.5f - corner;
	float riverPart = 0.0f, openPart = 0.0f, lakePart = 0.0f, shore = 0.0f;
	vec2 flow = vec2(0.0f), slope = vec2(0.0f);
	for (int i = 0; i < 4; i++)
	{
		const vec2 offset = vec2(float(i & 1), float(i >> 1));
		const vec2 parts = mix(1.0f - t, t, offset);
		const float part = parts.x * parts.y;
		const uint kind = GetWaterKind(corner + offset + 0.5f);
		const float angle = float((kind >> 2) & 31U) * 0.19634954f;
		const bool isRiver = kind >= 128U;
		riverPart += isRiver ? part : 0.0f;
		flow += isRiver ? part * float(kind & 3U) * vec2(cos(angle), sin(angle)) : vec2(0.0f);
		openPart += (!isRiver && kind != 0U) ? part : 0.0f;
		lakePart += (!isRiver && (kind & 64U) != 0U) ? part : 0.0f;
		const float distance = isRiver ? 3.0f : float(kind & 63U) * 0.25f;
		shore += part * distance;
		slope += distance * (2.0f * offset - 1.0f) * parts.yx;
	}

	const float river = riverPart / max(0.001f, riverPart + openPart);
	const float lake = lakePart / max(0.001f, openPart);
	flow *= 0.30f / max(0.001f, riverPart);

	// Day = 0, night = 1, sunrise and sunset are in between
	const float night = uPaletteBlend;
	const float dusk = 4.0f * night * (1.0f - night);
	const vec3 sky = mix(mix(vec3(0.36f, 0.62f, 0.72f), vec3(0.16f, 0.24f, 0.46f), night), vec3(0.95f, 0.50f, 0.22f), 0.75f * dusk);
	const vec3 sun = mix(mix(vec3(0.95f, 1.0f, 0.95f), vec3(0.55f, 0.70f, 1.0f), night), vec3(1.0f, 0.80f, 0.55f), 0.7f * dusk);

	// The bank and everything on it, upside down and moved by the waves
	const float wobble = sin(position.y * 9.0f + uTime * 2.1f) + sin(position.y * 5.3f - uTime * 1.4f + position.x);
	const vec2 moved = position + vec2(floor(wobble + 0.5f) * WaterPixel, 0.0f);
	int steps = shore > 3.5f ? WaterSearchSteps + 1 : 1; // Far out there is nothing to be reflected
	while (steps <= WaterSearchSteps && IsWater(moved - vec2(0.0f, float(steps) * WaterSearchStep)))
		steps++;

	if (steps <= WaterSearchSteps)
	{
		float bank = float(steps) * WaterSearchStep;
		if (!IsWater(moved - vec2(0.0f, bank - WaterPixel)))
			bank -= WaterPixel;

		const vec2 mirrored = moved - vec2(0.0f, 2.0f * bank);
		if (mirrored.y > 0.0f && !IsWater(mirrored))
		{
			const float fade = 1.0f - bank / (float(WaterSearchSteps) * WaterSearchStep);
			color = mix(color, SampleGround(mirrored) * vec3(0.55f, 0.75f, 0.85f), 0.55f * fade);
		}
	}

	// Few hard steps instead of soft transitions, like in the original graphics:
	// 0 = dark front of a wave, 1 = the water itself, 2 and 3 = back of a wave, 4 = its upper edge, 5 = foam
	int tone = 1;
	float depth = 1.0f;
	if (river + 0.7f * Noise(position * 2.5f) - 0.35f < 0.5f) // Ragged, so that there is no straight line at the mouth of a river
	{
		// Lakes are too small for the wind to build up waves. Theirs start flat in the middle and only rise near the shore.
		const vec2 windDirection = vec2(0.83f, 0.56f);
		const float shallow = 1.0f - smoothstep(1.0f, 4.5f, shore);
		const float landward = dot(slope, windDirection) * shallow; // > 0 where the wind blows away from the shore
		const float calm = 1.0f - 0.80f * smoothstep(-0.1f, 0.5f, landward) * (1.0f - lake);
		const float rise = mix(1.0f, 0.10f + 0.90f * shallow, lake) * calm;
		const vec2 wind = windDirection * mix(0.24f, 0.07f, lake);
		Wave big = GetWave(position, wind, mix(0.95f, 0.75f, lake), shore, slope, mix(0.24f, 0.28f, lake), 3.0f);
		big.Height *= rise;
		big.Strength *= rise;

		// Small ripples between them follow the same rules
		const vec2 rippleWind = vec2(0.62f, 0.78f) * mix(0.50f, 0.10f, lake);
		Wave ripple = GetWave(position, rippleWind, mix(1.5f, 1.3f, lake), shore, slope, 0.36f, 47.0f);

		tone = big.Height > 0.75f ? 3 : big.Height > 0.36f ? 2 : 1;
		if (ripple.Behind < 1.5f * WaterPixel && ripple.Strength > 0.55f)
			tone = max(tone, 2);
		if (big.Front > 0.0f && big.Height > 0.30f && lake < 0.5f) // Only high waves have a dark front
			tone = 0;

		if (big.Behind < WaterPixel)
			tone = big.Strength > 0.45f ? 4 : big.Strength > 0.22f ? 3 : big.Strength > 0.08f ? 2 : tone;

		// Where the wind blows the top off a high wave, foam trails behind the crest
		const float cap = (big.Strength - 0.60f) * 1.8f * (1.0f - lake) * (1.0f - shallow);
		if (big.Behind < cap * 0.55f && Noise(position * 7.0f + 11.0f) > 0.30f + big.Behind * 0.9f)
			tone = 5;

		// In shallow water they get too steep and break
		const float breaking = (1.0f - smoothstep(1.0f, 3.4f, shore)) * mix(1.0f, 0.5f, lake);
		if (big.Behind < 0.75f * breaking * big.Strength)
		{
			const float net = GetCellEdge(position * 3.2f + vec2(0.0f, 0.15f * uTime));
			if (net < 0.42f - 0.55f * big.Behind)
				tone = 5;
		}

		// The last bit of water that runs up the beach and back
		const float edge = 0.30f + 0.20f * sin(1.4f * uTime + 5.0f * Noise(position * 0.4f));
		if (abs(shore - edge) < 0.07f && Noise(position * 5.0f) > mix(0.35f, 0.6f, lake))
			tone = 5;

		depth = clamp(shore + 1.2f * Noise(position * 0.8f) - 0.6f, 0.0f, 5.0f) / 5.0f;
	}
	else
	{
		// Streaks that show where the river runs. Ponds have no current, only a slow and weak movement.
		const float speed = clamp(length(flow) * 3.0f, 0.0f, 1.0f);
		const float current = (GetCurrent(position, speed > 0.05f ? flow : vec2(0.10f, 0.05f)) - 0.5f) * mix(2.0f, 4.5f, speed);
		tone = current < -0.42f ? 0 : current > 0.30f ? 2 : 1;
		if (speed > 0.05f)
			tone = current > 0.80f ? 5 : current > 0.58f ? 4 : current > 0.42f ? 3 : tone;
		depth = 0.75f;
	}

	// Shallow water lets the bright ground shine through
	depth = floor(depth * 5.0f + 0.5f) / 5.0f;
	const float light = mix(1.0f, 0.45f, night);
	color += vec3(0.02f, 0.13f, 0.12f) * (1.0f - depth) * light;
	if (tone == 0)
		return color * 0.70f;

	color += sky * light * (tone == 1 ? 0.03f : tone == 2 ? 0.10f : tone == 3 ? 0.19f : 0.36f);
	return tone == 5 ? mix(color, sun, mix(0.62f, 0.36f, night)) : color;
}

// The channels in the houses of the Iskai. They have stone floors and only a little water that stands still, so there are no
// waves, no foam and no current. The basins already move in the original graphics.
vec3 ShineChannel(vec3 color, vec2 tilePosition)
{
	const vec2 position = (floor(tilePosition / WaterPixel) + 0.5f) * WaterPixel;
	// Waves that stand still and only swell up and down. No noise: its spots looked like rings that spread out from a point.
	const vec2 a = vec2(0.94f, 0.34f), b = vec2(-0.42f, 0.91f), c = vec2(0.64f, -0.77f); // The same as in FullscreenQuadSF.frag
	const float shimmer = sin(dot(position, a) * 7.4f) * sin(uTime * 0.90f)
		+ sin(dot(position, b) * 6.2f + 1.7f) * sin(uTime * 0.73f + 2.1f)
		+ sin(dot(position, c) * 9.3f + 4.0f) * sin(uTime * 1.07f + 4.2f);
	return color * (1.0f + 0.035f * shimmer);
}

bool IsLeaf(vec3 c) { return c.g > 1.12f * c.r && c.g > 1.18f * c.b && c.g > 0.10f; }
bool SameColor(vec4 a, vec4 b) { vec4 d = abs(a - b); return d.r + d.g + d.b < 0.06f && d.a < 0.5f; }

// One layer with the options: leaves in the wind and rounded pixels
vec4 GetFineLayer(uint tileId, vec2 tileUv, vec2 deltaX, vec2 deltaY, bool opaque)
{
	const vec2 tilePixels = uTileWorldSize;
	const vec2 texel = uTileUvSize / tilePixels;
	vec4 color = GetLayer(tileId, tileUv, deltaX, deltaY, opaque);

	if (flag(uEngineFlags, EF_X_WIND) && color.a > 0.5f && IsLeaf(color.rgb))
	{
		const vec2 at = iTilePosition;
		const float gust = 0.35f + 0.65f * XNoise(at * 0.22f - vec2(uTime * 0.45f, uTime * 0.16f));
		const float sway = sin(uTime * 2.3f + at.x * 1.7f + at.y * 0.9f + 5.0f * XNoise(at * 1.6f)) * gust * 1.25f;
		vec2 moved = tileUv + vec2(sway * texel.x, 0.35f * sway * texel.y);
		moved = clamp(moved, texel * 0.5f, uTileUvSize - texel * 0.5f);
		const vec4 other = GetLayer(tileId, moved, deltaX, deltaY, opaque);
		if (other.a > 0.5f && IsLeaf(other.rgb))
			color = other;
	}

	if (flag(uEngineFlags, EF_X_FINE))
	{
		const vec2 texSize = flag(uTilesetFlags, TSF_USE_ARRAY)
			? vec2(textureSize(sampler2DArray(uTileArray, uTileSampler), 0).xy) //! ? vec2(1)
			: vec2(textureSize(sampler2D(uTile, uTileSampler), 0)); //! : vec2(1);
		const vec2 low = vec2(0.5f), high = uTileUvSize * texSize - 0.5f;
		vec2 at[4];
		vec4 weight;
		XTaps(tileUv * texSize, (abs(deltaX) + abs(deltaY)) * texSize, at, weight);
		vec3 sum = vec3(0.0f);
		float alpha = 0.0f;
		for (int i = 0; i < 4; i++)
		{
			const vec4 c = GetLayer(tileId, clamp(at[i], low, high) / texSize, vec2(0.0f), vec2(0.0f), opaque);
			sum += c.rgb * c.a * weight[i];
			alpha += c.a * weight[i];
		}
		if (alpha < 0.5f) return vec4(0.0f);
		color = vec4(sum / alpha, 1.0f);

		// Surfaces: soft transitions between the pixels of the original. Only clear edges use the cut corners.
		const float scale = XScale(uEngineFlags);
		if (max(abs(deltaX.x) + abs(deltaY.x), abs(deltaX.y) + abs(deltaY.y)) * texSize.x < scale)
		{
			vec4 soft[4];
			XSoftTaps(tileUv * texSize, scale, at, weight);
			for (int i = 0; i < 4; i++)
				soft[i] = GetLayer(tileId, clamp(at[i], low, high) / texSize, vec2(0.0f), vec2(0.0f), opaque);
			color.rgb = XSoftMix(color.rgb, soft, weight, 0.16f);
		}
	}
	else if (flag(uEngineFlags, EF_X_ROUND))
	{
		const vec2 p = tileUv / texel;
		const vec2 f = fract(p) - 0.5f;
		const vec2 c = (floor(p) + 0.5f) * texel;
		const vec2 d = vec2(f.x < 0.0f ? -1.0f : 1.0f, f.y < 0.0f ? -1.0f : 1.0f) * texel;
		const vec2 low = texel * 0.5f, high = uTileUvSize - texel * 0.5f;
		const vec4 h = GetLayer(tileId, clamp(c + vec2(d.x, 0.0f), low, high), deltaX, deltaY, opaque);
		const vec4 v = GetLayer(tileId, clamp(c + vec2(0.0f, d.y), low, high), deltaX, deltaY, opaque);
		if (SameColor(h, v) && !SameColor(h, color) && abs(f.x) + abs(f.y) > 0.5f)
			color = h;
		else
		{
			const vec4 side = abs(f.x) > abs(f.y) ? h : v;
			const vec3 diff = abs(side.rgb - color.rgb);
			const float similar = 1.0f - smoothstep(0.08f, 0.36f, diff.r + diff.g + diff.b);
			if (side.a > 0.5f && color.a > 0.5f)
				color.rgb = mix(color.rgb, side.rgb, similar * smoothstep(0.15f, 0.5f, max(abs(f.x), abs(f.y))) * 0.5f);
		}
	}

	return color;
}

// The water of the houses: grey blue, but also dark blue pixels that twinkle, and the shadow below the edge, which consists of
// alternating dark pixels. The same as in WaterWaves2D.cs
bool IsShallowColor(vec3 c)
{
	return min(c.g, c.b) > 1.04f * c.r && max(c.g, c.b) >= 0.17f
		|| c.b > 1.4f * c.r && c.g > 1.05f * c.r
		|| max(c.g, c.b) < 0.17f && min(c.g, c.b) > 1.01f * c.r;
}

void main()
{
	vec2 tileUv = fract(iTilePosition) * uTileUvSize;
	ClampTileUV(tileUv);
	const vec2 deltaX = dFdx(iTilePosition) * uTileUvSize; // Not of tileUv, it jumps between the tiles. This gave thin lines there.
	const vec2 deltaY = dFdy(iTilePosition) * uTileUvSize;

	const uint tileIndex = 
		uint(
		floor(iTilePosition.y) * uMapWidth 
		+ 
		floor(iTilePosition.x));

	const uint combined = Map[tileIndex].Tile;
	const uint underlayId = GetTileId(combined, 0);
	const uint overlayId = GetTileId(combined, 16);

	vec4 color = vec4(0);
	uint layer = 0;
	bool isGlint = false;
	if (flag(uLayerFlags, TLF_DRAW_UNDERLAY))
	{
		bool opaque = flag(uLayerFlags, TLF_OPAQUE_UNDERLAY);
		// The fountain has painted waves, 7 pictures. With the calculated waves the ground below them has to stand still.
		if (flag(uLayerFlags, TLF_INDOOR_WATER) && flag(uEngineFlags, EF_X_MIRROR) && GetWaterKind(iTilePosition) != 0 && Tiles[underlayId].FrameCount > 1U)
		{
			const vec3 moving = GetLayer(underlayId, tileUv, deltaX, deltaY, opaque).rgb;
			gIsStill = true;
			const vec3 still = GetLayer(underlayId, tileUv, deltaX, deltaY, opaque).rgb;
			// The glints that are painted on the water are almost white, the stones beside it are brown. Not the plant that pumps.
			isGlint = min(still.r, min(still.g, still.b)) > 0.42f && still.b > 0.93f * still.r && still.g < 1.15f * still.b;
			gIsStill = (IsShallowColor(still) || isGlint) && moving.g < 1.25f * moving.b;
			isGlint = isGlint && gIsStill;
		}
		color = GetFineLayer(underlayId, tileUv, deltaX, deltaY, opaque);
		gIsStill = false;
		layer = Tiles[underlayId].Layer;
	}

	if (flag(uLayerFlags, TLF_DRAW_OVERLAY))
	{
		const uint overlayLayer = Tiles[overlayId].Layer;
		const vec4 overlayColor = GetFineLayer(overlayId, tileUv, deltaX, deltaY, false);

		const float overlayBlend = (overlayId != 0 && overlayColor.w > 0.5f) ? 1.0f : 0.0f;
		color = mix(color, overlayColor, overlayBlend);
		layer = max(layer, uint(overlayLayer * overlayBlend));
	}

	const bool isWater = color.a > 0.5f && min(color.g, color.b) > 1.12f * color.r && GetWaterKind(iTilePosition) != 0;
	if (flag(uEngineFlags, EF_X_DETAIL) && color.a > 0.5f && !isWater)
		color.rgb = XDetail(color.rgb, iTilePosition, uTileWorldSize.x, clamp(1.6f - 1.6f * fwidth(iTilePosition.x) * uTileWorldSize.x, 0.0f, 1.0f));

	if (flag(uLayerFlags, TLF_SHINING_WATER) && GetWaterKind(iTilePosition) != 0 && IsWater(iTilePosition))
		color.xyz = ShineWater(color.xyz, iTilePosition);

	bool isShallow = false;
	// The water has a blue grey that the borders, the plants and the bridges don't have
	const bool isFountain = flag(uLayerFlags, TLF_INDOOR_WATER) && GetWaterKind(iTilePosition) == 64U;
	if (flag(uLayerFlags, TLF_INDOOR_WATER) && GetWaterKind(iTilePosition) != 0 && (isGlint || IsShallowColor(color.rgb))
		&& (!isFountain || Tiles[underlayId].FrameCount > 1U)) // The other tiles of the fountain are only stones
	{
		if (!flag(uEngineFlags, EF_X_MIRROR)) // Otherwise FullscreenQuadSF.frag does it
			color.xyz = ShineChannel(color.xyz, iTilePosition);
		isShallow = true;
	}

	// color = NumToColor(Regions.length());
	// color = mix(color, NumToColor(overlayId), 1.0f);

	float depth = 1.0f - ceil(iTilePosition.y + layer - 1) / 4095.0f; // This should match DepthUtil.GetAbsDepth
#ifdef DEBUG
    if (flag(uEngineFlags, EF_RENDER_DEPTH))
		color = DepthToColor(depth);
#endif

	gl_FragDepth = depth;
	// Tells the shader for the whole picture that there is water, see FullscreenQuadSF.frag
	// Not in the houses: the basins there are small and full of edges, so the mirrored picture broke off in the middle
	if (isWater && flag(uEngineFlags, EF_X_MIRROR) && !flag(uLayerFlags, TLF_INDOOR_WATER))
		color.a = 250.0f / 255.0f;
	else if (isShallow && flag(uEngineFlags, EF_X_MIRROR)) // There the light only breaks, see ShallowShift
		color.a = 247.0f / 255.0f;
	else if (isFountain && flag(uEngineFlags, EF_X_MIRROR) && color.a > 0.5f
		&& !(color.b < 0.44f * color.r && color.r > 0.27f) // Not the golden edge
		&& !(color.g > 1.12f * color.r && color.g > 1.25f * color.b && color.g > 0.12f)) // Not the plant
		color.a = 246.0f / 255.0f; // Stones that can be under water, see Flood
	oColor = color;
}

