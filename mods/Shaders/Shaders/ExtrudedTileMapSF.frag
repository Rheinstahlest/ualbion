#include "ExtrudedTileMapSF.h.frag"
#include "CommonResources.glsl"

// This shader must not write gl_FragDepth: only then can the graphics card skip everything that is hidden behind a wall.
// The special depths of the floors and of the backs of the walls are made in ExtrudedTileMapSV.vert.

bool Option(uint flag) { return (uEngineFlags & flag) != 0; }

vec4 getFloor(vec3 coords)
{
	vec4 day = texture(sampler2DArray(DayFloors, TextureSampler), coords); //! vec4 day;
	if (uPaletteBlend <= 0.0f) return day; // The night only costs time then
	vec4 night = texture(sampler2DArray(NightFloors, TextureSampler), coords); //! vec4 night;
	return mix(day, night, uPaletteBlend);
}

vec4 getWall(vec3 coords)
{
	vec4 day = texture(sampler2DArray(DayWalls, TextureSampler), coords); //! vec4 day;
	if (uPaletteBlend <= 0.0f) return day;
	vec4 night = texture(sampler2DArray(NightWalls, TextureSampler), coords); //! vec4 night;
	return mix(day, night, uPaletteBlend);
}

// The same without looking at the neighbouring pixels of the screen, for calculations with many samples
vec4 GetTexel(vec3 coords, bool isWall)
{
	vec4 day = isWall
		? textureLod(sampler2DArray(DayWalls, TextureSampler), coords, 0.0f) //! ? vec4(1)
		: textureLod(sampler2DArray(DayFloors, TextureSampler), coords, 0.0f); //! : vec4(1);
	vec4 night = day;
	if (uPaletteBlend > 0.0f)
		night = isWall
			? textureLod(sampler2DArray(NightWalls, TextureSampler), coords, 0.0f) //! ? vec4(1)
			: textureLod(sampler2DArray(NightFloors, TextureSampler), coords, 0.0f); //! : vec4(1);
	return mix(day, night, uPaletteBlend);
}

#ifdef USE_PALETTE
vec4 Pal(float color)
{
	float palHeight = textureSize(sampler2D(uDayPalette, uPaletteSampler), 0).y; //! float palHeight = 1;
	vec2 uv = PaletteUv(color, uPaletteFrame, palHeight);

	vec4 day = texture(sampler2D(uDayPalette, uPaletteSampler), uv); //! vec4 day = vec4(0);
	vec4 night = texture(sampler2D(uNightPalette, uPaletteSampler), uv); //! vec4 night = vec4(0);
	return mix(day, night, uPaletteBlend);
}
#endif

// Brightness of the texture at a position, used as the height for the relief
float Height(vec2 uv, float layer, bool isWall)
{
	vec4 color = GetTexel(vec3(uv, layer), isWall);
#ifdef USE_PALETTE
	color = Pal(color[0]); //! {}
#endif
	return dot(color.rgb, vec3(0.299f, 0.587f, 0.114f));
}

// The same with even transitions between the pixels of the original (size = its size in pixels). With "More pixels" the
// picture has no big pixels any more, so the relief must not show them either.
float SoftHeight(vec2 uv, float layer, bool isWall, vec2 size)
{
	if ((uEngineFlags & EF_X_FINE) == 0) return Height(uv, layer, isWall);
	vec2 q = uv * size;
	vec2 c = floor(q - 0.5f) + 0.5f, t = q - c;
	t = t * t * (3.0f - 2.0f * t);
	return mix(
		mix(Height(c / size, layer, isWall), Height((c + vec2(1.0f, 0.0f)) / size, layer, isWall), t.x),
		mix(Height((c + vec2(0.0f, 1.0f)) / size, layer, isWall), Height((c + vec2(1.0f, 1.0f)) / size, layer, isWall), t.x), t.y);
}

// The colour of the texture after the palette
vec3 Texel(vec2 uv, float layer, bool isWall)
{
	vec4 color = GetTexel(vec3(uv, layer), isWall);
#ifdef USE_PALETTE
	color = Pal(color[0]); //! {}
#endif
	return color.rgb;
}

// Bright lines are mostly the painted light on an edge and not a ridge: above the average of the tile almost nothing gets higher.
// Only what is clearly darker than the tile itself is a joint. average = GetAverage
float Raised(float height, float average) { return min(height, average) + 0.15f * max(height - average, 0.0f); }

// 16 places that are spread over the tile
vec2 Spread(int i) { return (vec2(float(i & 3), float(i >> 2)) + 0.5f + 0.35f * vec2(float((i * 5) & 3) - 1.5f, float((i * 7) & 3) - 1.5f) * 0.66f) * 0.25f; }

float GetAverage(float layer, bool isWall)
{
	vec2 sum = vec2(0.0f);
	for (int i = 0; i < 16; i++)
	{
		vec4 color = GetTexel(vec3(Spread(i), layer), isWall);
#ifdef USE_PALETTE
		color = Pal(color[0]); //! {}
#endif
		if (color.a > 0.5f) sum += vec2(dot(color.rgb, vec3(0.299f, 0.587f, 0.114f)), 1.0f); // Small walls don't fill the picture
	}
	return sum.y > 0.0f ? max(sum.x / sum.y, 0.03f) : 0.4f;
}

// The colours of the water, in which nothing on the bank is painted. By day, at night they get too similar.
bool IsWaterColor(vec3 c) { return c.b > 0.80f * c.r && c.g > 0.92f * c.r; }

vec3 DayTexel(vec2 uv, float layer)
{
#ifdef USE_PALETTE
	return Texel(uv, layer, false);
#else
	return textureLod(sampler2DArray(DayFloors, TextureSampler), vec3(uv, layer), 0.0f).rgb; //! return vec3(1);
#endif
}

bool Same(vec3 a, vec3 b) { vec3 d = abs(a - b); return d.r + d.g + d.b < 0.07f; }

// Rounds the steps of the big pixels: if the two neighbours of a corner have the same colour then the corner belongs to them
vec3 RoundPixels(vec3 color, vec2 uv, float layer, bool isWall, vec2 size, float fade)
{
	vec2 p = uv * size;
	vec2 f = fract(p) - 0.5f;
	vec2 c = (floor(p) + 0.5f) / size;
	vec2 d = vec2(f.x < 0.0f ? -1.0f : 1.0f, f.y < 0.0f ? -1.0f : 1.0f) / size;
	float corner = abs(f.x) + abs(f.y);
	vec3 h = Texel(c + vec2(d.x, 0.0f), layer, isWall), v = Texel(c + vec2(0.0f, d.y), layer, isWall);
	if (Same(h, v) && !Same(h, color)
		&& !(Same(color, Texel(c + vec2(d.x, -d.y), layer, isWall)) && Same(color, Texel(c + vec2(-d.x, d.y), layer, isWall))))
		color = mix(color, (h + v) * 0.5f, smoothstep(0.44f, 0.60f, corner) * fade);
	// Similar colours go over into each other near the edges, so that surfaces look less like stairs
	vec3 side = abs(f.x) > abs(f.y) ? h : v;
	vec3 diff = abs(side - color);
	float similar = 1.0f - smoothstep(0.10f, 0.42f, diff.r + diff.g + diff.b);
	return mix(color, side, similar * smoothstep(0.15f, 0.5f, max(abs(f.x), abs(f.y))) * 0.5f * fade);
}

float FigureShade(vec3 position, vec4 figure)
{
	if (figure.w <= 0.0f) return 1.0f;
	float d = length(position.xz - figure.xy) / max(figure.z, 1.0f);
	return 1.0f - 0.60f * figure.w * smoothstep(1.0f, 0.15f, d);
}

#define EFFECT_RELIEF  1
#define EFFECT_TORCH   2
#define EFFECT_CORNERS 4
#define EFFECT_LAMPS   8
#define EFFECT_CEILING 16
#define EFFECT_CLOUDS  32
#define EFFECT_WATER   64
#define EFFECT_NO_DUNGEON 128

bool HasWall(uint neighbour) { return ((iFlags >> (12U + neighbour)) & 1U) != 0; } // W, E, N, S, NW, NE, SW, SE

// How much a corner is shaded, depending on the distance in tiles
float CornerShade(float dist)
{
	float t = clamp(1.0f - dist / 0.4f, 0.0f, 1.0f);
	return 1.0f - 0.55f * t * t;
}

// Light doesn't get into corners well, so they are darker. Which corners there are depends on the walls next to the tile.
float GetCornerShade(vec2 pos, vec3 normal, int effects)
{
	float result = 1.0f;
	float height = uScale.y / uScale.x; // In tiles

	if (abs(normal.y) > 0.5f) // Floor or ceiling
	{
		bool w = HasWall(0U), e = HasWall(1U), n = HasWall(2U), s = HasWall(3U);
		if (w) result *= CornerShade(pos.x);
		if (e) result *= CornerShade(1.0f - pos.x);
		if (n) result *= CornerShade(pos.y);
		if (s) result *= CornerShade(1.0f - pos.y);
		if (HasWall(4U) && !w && !n) result *= CornerShade(length(pos));
		if (HasWall(5U) && !e && !n) result *= CornerShade(length(vec2(1.0f - pos.x, pos.y)));
		if (HasWall(6U) && !w && !s) result *= CornerShade(length(vec2(pos.x, 1.0f - pos.y)));
		if (HasWall(7U) && !e && !s) result *= CornerShade(length(vec2(1.0f - pos.x, 1.0f - pos.y)));
		return result;
	}

	float y = iLocal.y + 0.5f;
	result *= CornerShade(y * height);
	if ((effects & EFFECT_CEILING) != 0)
		result *= CornerShade((1.0f - y) * height);

	// The neighbours in front of the wall, to the left and to the right
	if (abs(normal.x) > abs(normal.z))
	{
		uint side = normal.x > 0 ? 1U : 0U;
		if (HasWall(4U + side)) result *= CornerShade(pos.y);
		if (HasWall(6U + side)) result *= CornerShade(1.0f - pos.y);
	}
	else
	{
		uint side = normal.z > 0 ? 2U : 0U;
		if (HasWall(4U + side)) result *= CornerShade(pos.x);
		if (HasWall(5U + side)) result *= CornerShade(1.0f - pos.x);
	}
	return result;
}

// The light of the lamps, 0..1. It was calculated for the corners of the tile (see DungeonLamps.cs).
float GetLampLight(vec2 pos)
{
	float nw = float((iFlags >> 20) & 7U), ne = float((iFlags >> 23) & 7U);
	float sw = float((iFlags >> 26) & 7U), se = float((iFlags >> 29) & 7U);
	return mix(mix(nw, ne, pos.x), mix(sw, se, pos.x), pos.y) / 7.0f;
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
	vec2 cell = floor(p);
	vec2 t = p - cell;
	t = t * t * (3.0f - 2.0f * t);
	return mix(
		mix(Hash(cell), Hash(cell + vec2(1, 0)), t.x),
		mix(Hash(cell + vec2(0, 1)), Hash(cell + vec2(1, 1)), t.x), t.y);
}

// Clouds that drift with the wind. Only by day.
float GetCloudShade(vec2 position)
{
	vec2 p = (position - vec2(0.83f, 0.56f) * 0.10f * uTime) / 5.0f;
	float cloud = 0.65f * Noise(p) + 0.35f * Noise(p * 2.7f + 9.0f);
	return 1.0f - 0.34f * smoothstep(0.50f, 0.66f, cloud) * (1.0f - uPaletteBlend);
}

// The slope of the water, position in tiles. The wind is the same as on the 2D maps, fine = 0 in the distance.
vec2 GetWaterSlope(vec2 p, float fine)
{
	vec2 bend = 1.4f * vec2(Noise(p * 0.8f), Noise(p * 0.8f + 17.3f));
	const vec2 a = vec2(0.83f, 0.56f), b = vec2(-0.35f, 0.94f), c = vec2(0.98f, -0.20f), d = vec2(0.30f, 0.95f);
	vec2 slope = a * cos(dot(p, a) * 6.0f - 1.3f * uTime + bend.x) + 0.8f * b * cos(dot(p, b) * 8.7f - 1.6f * uTime + 2.0f * bend.y);
	slope += fine * (0.7f * c * cos(dot(p, c) * 17.0f - 2.3f * uTime + 3.0f * bend.y) + 0.6f * d * cos(dot(p, d) * 27.0f - 2.9f * uTime + 4.0f * bend.x));
	return slope;
}

// Light that the waves gather on the ground: a net of thin bright lines
float GetCaustics(vec2 p)
{
	vec2 q = p * 3.1f + 0.5f * vec2(sin(uTime * 0.50f + p.y * 2.0f), cos(uTime * 0.43f + p.x * 2.0f));
	float first = 1.0f - abs(2.0f * Noise(q + vec2(0.16f, 0.10f) * uTime) - 1.0f);
	float second = 1.0f - abs(2.0f * Noise(q * 1.37f + 21.0f - vec2(0.12f, 0.15f) * uTime) - 1.0f);
	float net = first * second;
	net *= net;
	return net * net;
}

// Round stones on the ground, every one has its own brightness. 0 = the gap between them
float GetPebbles(vec2 p, float fine)
{
	vec2 q = p * 7.0f + 1.1f * vec2(Noise(p * 5.0f), Noise(p * 5.0f + 23.0f)), cell = floor(q);
	float first = 9.0f, second = 9.0f, tone = 0.5f;
	for (int i = 0; i < 9; i++)
	{
		vec2 c = cell + vec2(float(uint(i) % 3U), float(uint(i) / 3U)) - 1.0f;
		float h = Hash(c);
		vec2 d = c + 0.5f + 0.38f * vec2(cos(h * 40.0f), sin(h * 40.0f)) - q;
		float l = dot(d, d);
		if (l < first) { second = first; first = l; tone = h; }
		else second = min(second, l);
	}
	float gap = smoothstep(0.02f, 0.26f, sqrt(second) - sqrt(first));
	return mix(0.5f, (0.45f + 0.55f * gap) * (0.25f + 0.75f * tone), fine);
}

// The water of the cities. Near the party one looks into it down to the ground, further away it mirrors the sky.
// average = the colour of the water of this map without the painted waves
vec3 ShineWater(vec3 color, vec3 average, vec2 position)
{
	const float depth = 0.55f; // Tiles. The original only has a flat picture, so the ground is invented
	float distance = length(iRelative) / uScale.x; // In tiles
	float fine = clamp(1.5f - 0.16f * distance, 0.0f, 1.0f); // Distant waves are smaller than a pixel
	vec3 sight = normalize(iRelative);

	vec2 slope = GetWaterSlope(position, fine) * 0.045f * (0.35f + 0.65f * fine);
	vec3 normal = normalize(vec3(-slope.x, 1.0f, -slope.y));

	float night = uPaletteBlend;
	float dusk = 4.0f * night * (1.0f - night);
	vec3 sky = mix(mix(vec3(0.46f, 0.68f, 0.76f), vec3(0.10f, 0.15f, 0.30f), night), vec3(0.90f, 0.50f, 0.28f), 0.32f * dusk);
	vec3 sun = mix(mix(vec3(1.0f, 1.0f, 0.94f), vec3(0.60f, 0.72f, 1.0f), night), vec3(1.0f, 0.75f, 0.45f), dusk);
	vec3 daylight = mix(vec3(1.0f), vec3(0.16f, 0.22f, 0.36f), night);

	// The line of sight breaks at the surface and goes on down to the ground
	vec3 below = refract(sight, normal, 0.75f);
	float way = depth / max(-below.y, 0.30f);
	vec2 ground = position + below.xz * way;
	float shade = GetPebbles(ground, fine);
	vec3 bottom = mix(vec3(0.30f, 0.29f, 0.21f), vec3(0.80f, 0.74f, 0.56f), 0.65f * shade + 0.35f * Noise(ground * 1.7f));
	bottom *= 1.0f + 1.8f * GetCaustics(ground) * fine * mix(1.0f, 0.35f, night);

	// Water swallows red first. The longer the way, the more only its own colour is left.
	vec3 clear = exp(-(way + 0.30f * depth) * vec3(1.70f, 0.72f, 0.52f));
	vec3 body = mix(average, color, 0.14f) * vec3(0.66f, 1.00f, 1.18f); // A trace of the painted waves stays
	vec3 result = bottom * daylight * clear + body * (1.0f - clear) * 0.92f;
	result *= 1.0f + 1.6f * dot(slope, vec2(0.7f, 0.7f)); // The side of the waves that looks to the light

	vec3 toEye = -sight;
	float facing = clamp(dot(normal, toEye), 0.0f, 1.0f);
	result = mix(result, sky, 0.03f + 0.62f * pow(1.0f - facing, 5.0f));

	// Sparkles where a wave throws the sun into the eyes
	vec3 half_ = normalize(toEye + normalize(vec3(-0.55f, 0.62f, -0.40f)));
	return result + sun * pow(max(dot(normal, half_), 0.0f), 240.0f) * fine * mix(0.45f, 0.25f, night);
}

void main()
{
	int effects = int(uShade.x + 0.5f);
	vec2 tilePos = clamp(iLocal.xz + 0.5f, 0.0f, 1.0f);
	vec3 dx = dFdx(iRelative), dy = dFdy(iRelative);
	vec3 normal = cross(dx, dy);
	normal = normal / max(length(normal), 1e-10f);
	if (dot(normal, iRelative) > 0) normal = -normal; // Towards the camera

	// The torch is held a bit above and to the right of the eyes, so that the light doesn't come straight from the front
	vec3 cameraRight = vec3(uView[0][0], uView[1][0], uView[2][0]);
	vec3 toTorch = normalize(cameraRight * uScale.x * 0.25f + vec3(0, uScale.x * 0.15f, 0) - iRelative);

	bool isWallFace = (iFlags & TF_TEXTURE_TYPE_MASK) == TF_TEXTURE_TYPE_WALL;
	bool isFloorFace = (iFlags & TF_TEXTURE_TYPE_MASK) == TF_TEXTURE_TYPE_FLOOR;
	vec3 cameraPosition = -(transpose(mat3(uView)) * uView[3].xyz);
	vec3 worldPosition = cameraPosition + iRelative;
	vec2 tilePosition = (worldPosition - uOrigin.xyz).xz / uScale.xz + 0.5f;
	vec2 texCoords = iTexCoords;
	vec2 texSize = isWallFace
		? vec2(textureSize(sampler2DArray(DayWalls, TextureSampler), 0).xy)
		: vec2(textureSize(sampler2DArray(DayFloors, TextureSampler), 0).xy);
	vec2 fineSize = texSize;
	texSize /= XScale(uEngineFlags); // In pixels of the original
	vec2 perPixel = fwidth(iTexCoords) * texSize;
	float nearFade = clamp(2.0f - max(perPixel.x, perPixel.y), 0.0f, 1.0f); // Distant texels are smaller than a pixel
	float lightStrength = uOrigin.w, shadowStrength = uRotation.w;

	// How the coordinates of the texture change along the surface
	vec2 changeX = dFdx(iTexCoords), changeY = dFdy(iTexCoords);
	vec3 gradU = vec3(0.0f), gradV = vec3(0.0f);
	{
		vec3 side1 = cross(dy, normal), side2 = cross(normal, dx);
		float area = dot(dx, side1);
		if (abs(area) > 1e-8f)
		{
			gradU = (side1 * changeX.x + side2 * changeY.x) / area;
			gradV = (side1 * changeX.y + side2 * changeY.y) / area;
		}
	}

	float floorLayer   = float(iTextures & 0x000000ff);
	float ceilingLayer = float((iTextures & 0x0000ff00) >> 8);
	float wallLayer    = float((iTextures & 0x00ff0000) >> 16);
	float overlayLayer = float((iTextures & 0xff000000) >> 24);

	float thisLayer = isWallFace ? wallLayer : isFloorFace ? floorLayer : ceilingLayer;

	bool mayBeRough = nearFade > 0.0f && (iFlags & (TF_WATER | TF_NO_TEXTURE)) == 0;
	float average = mayBeRough && (Option(EF_X_PARALLAX) || Option(EF_X_MATERIAL) || (effects & EFFECT_RELIEF) != 0)
		? GetAverage(thisLayer, isWallFace) : 1.0f;

	// Real depth: follow the line of sight into the surface until it hits something. Dark parts are joints and lie deeper.
	float sink = 0.0f;
	if (Option(EF_X_PARALLAX) && mayBeRough)
	{
		vec3 sight = normalize(iRelative);
		float facing = max(abs(dot(sight, normal)), 0.22f);
		float along = abs(normal.x) > 0.5f ? tilePos.y : tilePos.x;
		vec2 toEdge = isWallFace ? vec2(min(along, 1.0f - along), 0.5f - abs(iLocal.y)) : min(tilePos, 1.0f - tilePos);
		float edge = smoothstep(0.0f, 0.05f, min(toEdge.x, toEdge.y)); // The corners of the walls have to fit together
		float maxDepth = uScale.x * 0.040f * edge * nearFade;
		vec2 slide = vec2(dot(gradU, sight), dot(gradV, sight)) * maxDepth / facing;
		const int count = 14;
		float before = 0.0f;
		for (int i = 1; i <= count; i++)
		{
			float d = float(i) / float(count);
			vec2 at = iTexCoords + slide * d;
			float height = Option(EF_X_FINE) ? SoftHeight(at, thisLayer, isWallFace, texSize)
				: Height(at, thisLayer, isWallFace) * 0.55f + 0.25f * (Height(at + vec2(1.5f, 0.0f) / texSize, thisLayer, isWallFace) + Height(at - vec2(0.0f, 1.5f) / texSize, thisLayer, isWallFace)) * 0.9f;
			float surface = 1.0f - smoothstep(0.25f * average, 0.65f * average, height);
			if (d >= surface) { sink = mix(before, d, 0.5f); texCoords = iTexCoords + slide * sink; break; }
			before = d;
			sink = d;
			texCoords = at;
		}
	}

	vec4 color;
	switch (iFlags & TF_TEXTURE_TYPE_MASK)
	{
		case TF_TEXTURE_TYPE_FLOOR:
			color = getFloor(vec3(texCoords, floorLayer)); //! {}
			break;
		case TF_TEXTURE_TYPE_CEILING:
			color = getFloor(vec3(texCoords, ceilingLayer)); //! {}
			break;
		case TF_TEXTURE_TYPE_WALL:
			color = getWall(vec3(texCoords, wallLayer)); //! {}
			break;
	}

#ifdef USE_PALETTE
	color = Pal(color[0]); //! {}
#endif

	if (Option(EF_X_FINE) && color.a > 0.0f)
	{
		vec2 at[4];
		vec4 weight;
		XTaps(texCoords * fineSize, fwidth(iTexCoords) * fineSize, at, weight);
		vec3 sum = vec3(0.0f);
		float count = 0.0f;
		for (int i = 0; i < 4; i++)
		{
			vec4 c = isWallFace ? getWall(vec3(at[i] / fineSize, thisLayer)) : getFloor(vec3(at[i] / fineSize, thisLayer));
#ifdef USE_PALETTE
			c = Pal(c[0]); //! {}
#endif
			float w = c.a > 0.5f ? weight[i] : 0.0f;
			sum += c.rgb * w;
			count += w;
		}
		if (count > 0.05f) color.rgb = sum / count;

		// No soft transitions between the pixels of the original here: close to a wall they are so large that everything got blurred
	}
	else if (Option(EF_X_ROUND) && nearFade > 0.0f && color.a > 0.0f)
		color = vec4(RoundPixels(color.rgb, texCoords, thisLayer, isWallFace, texSize, nearFade), color.a);

	bool isWater = isFloorFace && (iFlags & TF_WATER) != 0 && color.a > 0.0f && IsWaterColor(DayTexel(texCoords, floorLayer)); // Rocks and plants in the water have warm colours

	vec2 surfacePosition = isWallFace ? vec2(tilePosition.x + tilePosition.y, iLocal.y * uScale.y / uScale.x) : tilePosition;
	if (Option(EF_X_DETAIL) && !isWater)
		color = vec4(XDetail(color.rgb, surfacePosition + (texCoords - iTexCoords), texSize.x, nearFade), color.a);
	if (sink > 0.0f)
		color = vec4(color.rgb * (1.0f - 0.38f * sink * nearFade), color.a); // Less light gets into the joints

	if (isFloorFace && uFigure0.w > 0.0f)
	{
		float shade = FigureShade(worldPosition, uFigure0) * FigureShade(worldPosition, uFigure1) * FigureShade(worldPosition, uFigure2) * FigureShade(worldPosition, uFigure3)
			* FigureShade(worldPosition, uFigure4) * FigureShade(worldPosition, uFigure5) * FigureShade(worldPosition, uFigure6) * FigureShade(worldPosition, uFigure7);
		color = vec4(color.rgb * max(0.3f, mix(1.0f, shade, shadowStrength)), color.a);
	}

	// Keep-alive: reference the set-0 palette resources so glslang doesn't strip
	// their declarations from the SPIR-V module. Veldrid.SPIRV assigns D3D11
	// registers from the surviving declarations only, while Veldrid binds by the
	// full resource-set layout — when these were stripped every later texture
	// shifted down a slot and the dungeon sampled the palette textures instead of
	// the wall/floor atlases (the "striped walls" bug). The flag bit is never set
	// at runtime so this contributes nothing to the image.
	if ((uEngineFlags & 0x40000000U) != 0)
		color += texture(sampler2D(uDayPalette, uPaletteSampler), vec2(0.5))
		       + texture(sampler2D(uNightPalette, uPaletteSampler), vec2(0.5));

	// Dungeon ambient lighting: LABDATA Lighting is percent-scale (the original multiplies
	// it with a constant and divides by 100 — freealbion wiki). 0 means "no lighting data"
	// (render at full brightness); otherwise clamp so dungeons never go fully black. The
	// Light spell raises uAmbient at runtime.
	float ambient = uAmbient == 0u ? 1.0f : clamp(float(uAmbient) / 100.0f, 0.15f, 1.0f);
	color = vec4(color.rgb * ambient, color.a);

	// #33 (opt-in, default off): synthetic bump/relief. The brightness of the texture is used as its height, and the
	// slope between the neighbouring texels is lit from the top left. (Not with dFdx/dFdy: these are 0 inside the big
	// texels and so only gave noisy lines at their edges, which flickered while walking.)
	if ((effects & EFFECT_RELIEF) != 0)
	{
		bool isWall = (iFlags & TF_TEXTURE_TYPE_MASK) == TF_TEXTURE_TYPE_WALL;
		float layer = isWall ? wallLayer : (iFlags & TF_TEXTURE_TYPE_MASK) == TF_TEXTURE_TYPE_CEILING ? ceilingLayer : floorLayer;
		vec2 size = isWall
			? vec2(textureSize(sampler2DArray(DayWalls, TextureSampler), 0).xy)
			: vec2(textureSize(sampler2DArray(DayFloors, TextureSampler), 0).xy);
		size /= Option(EF_X_FINE) ? XScale(uEngineFlags) : 1.0f;
		vec2 texel = vec2(1.0f) / size;
		float slopeX = Raised(SoftHeight(texCoords + vec2(texel.x, 0), layer, isWall, size), average) - Raised(SoftHeight(texCoords - vec2(texel.x, 0), layer, isWall, size), average);
		float slopeY = Raised(SoftHeight(texCoords + vec2(0, texel.y), layer, isWall, size), average) - Raised(SoftHeight(texCoords - vec2(0, texel.y), layer, isWall, size), average);
		vec3 nrm = normalize(vec3(-slopeX * 3.0f, -slopeY * 3.0f, 1.0f));
		vec3 lightDir = normalize(vec3(-0.6f, -0.8f, 1.0f));
		if ((effects & EFFECT_TORCH) != 0)
		{
			// Direction of the torch relative to the texture
			vec2 du = dFdx(iTexCoords), dv = dFdy(iTexCoords);
			vec3 dyn = cross(dy, normal), dxn = cross(normal, dx);
			vec3 tangent = dyn * du.x + dxn * dv.x, bitangent = dyn * du.y + dxn * dv.y;
			float handedness = dot(dx, dyn) < 0 ? -1.0f : 1.0f;
			lightDir = vec3(
				dot(toTorch, tangent) / max(length(tangent), 1e-10f) * handedness,
				dot(toTorch, bitangent) / max(length(bitangent), 1e-10f) * handedness,
				max(dot(toTorch, normal), 0.35f));
			lightDir = normalize(lightDir);
		}
		float light = max(dot(nrm, lightDir), 0.0f) / lightDir.z; // 1 = flat

		// Distant texels are smaller than a pixel, there the relief would only flicker
		vec2 texelsPerPixel = fwidth(iTexCoords) * size;
		float fade = clamp(2.0f - max(texelsPerPixel.x, texelsPerPixel.y), 0.0f, 1.0f);
		color = vec4(color.rgb * mix(1.0f, Option(EF_X_FINE) ? clamp(mix(1.0f, light, 0.45f), 0.7f, 1.25f) : clamp(light, 0.35f, 1.6f), fade), color.a);
	}

	// What is it made of? Guessed from the colour: grey = stone or metal, green = plants, brown = wood
	if (Option(EF_X_MATERIAL) && !isWater && color.a > 0.0f)
	{
		vec3 t = Texel(texCoords, thisLayer, isWallFace);
		if (Option(EF_X_FINE) && nearFade > 0.0f) // Whole areas are metal or stone, not single pixels
		{
			vec2 r = 1.2f / texSize;
			t = 0.2f * (t + Texel(texCoords + r, thisLayer, isWallFace) + Texel(texCoords - r, thisLayer, isWallFace)
				+ Texel(texCoords + vec2(r.x, -r.y), thisLayer, isWallFace) + Texel(texCoords + vec2(-r.x, r.y), thisLayer, isWallFace));
		}
		float high = max(t.r, max(t.g, t.b)), low = min(t.r, min(t.g, t.b));
		float saturation = (high - low) / max(high, 0.02f);
		float metal = smoothstep(0.24f, 0.08f, saturation) * smoothstep(0.16f, 0.45f, high) * smoothstep(-0.03f, 0.03f, t.b - t.r * 0.94f);
		float stone = smoothstep(0.35f, 0.15f, saturation) * (1.0f - metal);
		float plant = smoothstep(0.02f, 0.14f, t.g - max(t.r, t.b));
		vec2 texel = vec2(1.0f) / texSize;
		float hu = 0.0f, hv = 0.0f;
		if (nearFade > 0.0f) // Further away nobody sees it
		{
			hu = Raised(SoftHeight(texCoords + vec2(texel.x, 0), thisLayer, isWallFace, texSize), average) - Raised(SoftHeight(texCoords - vec2(texel.x, 0), thisLayer, isWallFace, texSize), average);
			hv = Raised(SoftHeight(texCoords + vec2(0, texel.y), thisLayer, isWallFace, texSize), average) - Raised(SoftHeight(texCoords - vec2(0, texel.y), thisLayer, isWallFace, texSize), average);
		}
		vec3 dirU = gradU / max(length(gradU), 1e-6f), dirV = gradV / max(length(gradV), 1e-6f);
		float rough = XNoise(surfacePosition * texSize.x * 1.6f) - 0.5f;
		vec3 bumped = normalize(normal - (dirU * (hu + 0.10f * rough) + dirV * (hv - 0.10f * rough)) * mix(1.5f, 0.8f, metal) * (Option(EF_X_FINE) ? 0.6f : 1.0f) * nearFade);

		bool isOutside = (effects & EFFECT_NO_DUNGEON) != 0;
		vec3 toSun = normalize(vec3(-0.55f, 0.62f, -0.40f));
		vec3 light = isOutside ? toSun : toTorch;
		vec3 lightColor = isOutside ? mix(vec3(1.0f, 0.95f, 0.85f), vec3(0.45f, 0.55f, 0.85f), uPaletteBlend) : vec3(1.0f, 0.78f, 0.50f);
		vec3 toEye = -normalize(iRelative);
		vec3 half_ = normalize(light + toEye);
		float shine = pow(max(dot(bumped, half_), 0.0f), mix(mix(10.0f, 22.0f, plant), 54.0f, metal));
		float power = metal * 0.85f + plant * 0.34f + stone * 0.10f + 0.06f;
		float reach = isOutside ? 1.0f : 1.0f / (1.0f + pow(length(iRelative) / (uScale.x * 3.0f), 2.0f));

		// Metal reflects its surroundings: bright above, dark below, with soft streaks
		vec3 mirrored = reflect(-toEye, bumped);
		float sky = smoothstep(-0.5f, 0.8f, mirrored.y) * 0.75f + 0.5f * XNoise(vec2(atan(mirrored.x, mirrored.z) * 3.0f, mirrored.y * 5.0f));
		vec3 metalColor = color.rgb * (0.45f + 1.15f * sky);
		float edgeLight = pow(1.0f - clamp(dot(bumped, toEye), 0.0f, 1.0f), 4.0f);
		vec3 result = mix(color.rgb, metalColor, 0.6f * metal * nearFade);
		result += mix(lightColor, vec3(1.0f), 0.4f) * lightStrength * reach * shine * power * (0.35f + high) * 0.8f;
		result += color.rgb * edgeLight * (0.6f * metal + 0.25f * plant) * reach;
		color = vec4(result, color.a);
	}

	if ((effects & (EFFECT_CLOUDS | EFFECT_WATER)) != 0)
	{
		vec3 camera = -(transpose(mat3(uView)) * uView[3].xyz);
		vec2 position = (camera + iRelative - uOrigin.xyz).xz / uScale.xz; // In tiles

		// Rocks and plants in the water have warm colours
		bool isFloor = (iFlags & TF_TEXTURE_TYPE_MASK) == TF_TEXTURE_TYPE_FLOOR;
		if ((effects & EFFECT_WATER) != 0 && isWater)
		{
			vec3 sum = vec3(0.0f);
			float count = 0.0f;
			for (int i = 0; i < 16; i++) // The painted waves are only wanted a little, so use the average of the water of this tile
			{
				if (!IsWaterColor(DayTexel(Spread(i), floorLayer))) continue;
				sum += Texel(Spread(i), floorLayer, false);
				count += 1.0f;
			}
			color = vec4(ShineWater(color.rgb, count > 0.0f ? sum / count : color.rgb, position), color.a);
		}
		if ((effects & EFFECT_CLOUDS) != 0)
			color = vec4(color.rgb * mix(1.0f, GetCloudShade(position), shadowStrength), color.a);
	}

	if ((effects & EFFECT_CORNERS) != 0)
		color = vec4(color.rgb * max(0.1f, mix(1.0f, GetCornerShade(tilePos, normal, effects), shadowStrength)), color.a);

	// Lamps: the original darkness gets less around them, and everything gets a warm tone. In the cities they only shine at night.
	float lamp = 0.0f;
	if ((effects & EFFECT_LAMPS) != 0)
	{
		lamp = GetLampLight(tilePos) * ((effects & EFFECT_NO_DUNGEON) == 0 ? 1.0f : uPaletteBlend);
		lamp *= 0.96f + 0.04f * sin(uTime * 9.0f) * sin(uTime * 5.3f);
		if (Option(EF_X_FLICKER))
			lamp *= 0.72f + 0.48f * XNoise(vec2(uTime * 6.0f, dot(floor(tilePosition / 3.0f), vec2(3.7f, 9.1f)))) + 0.10f * XNoise(vec2(uTime * 19.0f, 4.0f));
		lamp = clamp(lamp * lightStrength, 0.0f, 1.4f);
		color = vec4(color.rgb * (vec3(1.0f) + lamp * vec3(1.0f, 0.5f, 0.12f)), color.a);
	}

	// The darkness of the dungeons: 64 steps that depend on the distance and on the light (see DungeonLighting.cs).
	// uShade = (relief, slope per world unit, start, step size), step size 0 = off
	if (uShade.w > 0.0f)
	{
		float darkness;
		if ((effects & (EFFECT_TORCH | EFFECT_NO_DUNGEON)) == EFFECT_TORCH)
		{
			// The same range as in the original, but without steps, and depending on the angle between the surface and the light
			float flicker = 1.0f + 0.03f * sin(uTime * 11.0f) * sin(uTime * 7.3f);
			if (Option(EF_X_FLICKER))
				flicker = 0.88f + 0.26f * XNoise(vec2(uTime * 5.5f, 1.0f)) + 0.08f * XNoise(vec2(uTime * 17.0f, 6.0f));
			flicker /= max(0.3f, lightStrength);
			darkness = clamp((length(iRelative) * flicker * uShade.y - uShade.z) / uShade.w / 63.0f, 0.0f, 1.0f);
			float angle = 0.5f + 0.6f * max(dot(normal, toTorch), 0.0f);
			vec3 warm = mix(vec3(1.22f, 0.97f, 0.70f), vec3(1.0f, 0.8f, 0.6f), darkness);
			color = vec4(color.rgb * angle * warm, color.a);
		}
		else
		{
			float steps = floor(clamp((iViewDepth * uShade.y - uShade.z) / uShade.w, 0.0f, 63.0f));
			if ((iFlags & TF_TEXTURE_TYPE_MASK) == TF_TEXTURE_TYPE_WALL)
			{
				// Walls that face the north or the south get less dark (MAIN.EXE 0x1a157, 0x134d8c, 0xbf2fe, 0xbfb97)
				float side = normal.z < -0.5f ? 20.0f : normal.z > 0.5f ? 18.0f : normal.x < -0.5f ? 1.0f : 0.0f;
				steps = max(0.0f, steps - floor(side * float(effects >> 8) / 100.0f));
			}
			darkness = steps / 63.0f;
		}

		if ((effects & EFFECT_NO_DUNGEON) == 0)
			darkness *= 1.0f - 0.85f * min(lamp, 1.0f);
		darkness = min(darkness, 1.0f - uVerticalSpacing.w); // Option: dark places are at least this bright
#ifdef USE_PALETTE
		vec3 darkColor = Pal(float(uFogColor >> 24) / 255.0f).rgb; // The haze of the cities gets darker at night
#else
		vec3 darkColor = vec3(
			float(uFogColor & 0xFFu) / 255.0f,
			float((uFogColor >> 8) & 0xFFu) / 255.0f,
			float((uFogColor >> 16) & 0xFFu) / 255.0f);
#endif
		color = vec4(mix(color.rgb, darkColor, darkness), color.a);
	}

	// #39 (opt-in, default off): distance fog. uFog = (startDist, endDist, enable, _). Distant
	// geometry fades toward the map's background/fog colour, giving real depth cueing instead of
	// the flat full-bright look. Skipped for fully-transparent texels so it never tints holes.
	if (uFog.z > 0.5f && color.a > 0.0f)
	{
		float fog = clamp((iViewDepth - uFog.x) / max(uFog.y - uFog.x, 0.0001f), 0.0f, 1.0f);
		// Fade distant geometry toward the map's fog/background colour. When the map has no fog colour
		// (uFogColor == 0) this darkens with distance, i.e. a torch-light falloff - the faithful reading
		// of "real lighting" for a dungeon crawler. uFog.w scales the maximum strength (0..1).
#ifdef USE_PALETTE
		vec3 fogColor = Pal(float(uFogColor >> 24) / 255.0f).rgb; // Like the haze of the cities: darker at night
#else
		vec3 fogColor = vec3(
			float(uFogColor & 0xFFu) / 255.0f,
			float((uFogColor >> 8) & 0xFFu) / 255.0f,
			float((uFogColor >> 16) & 0xFFu) / 255.0f);
#endif
		color = vec4(mix(color.rgb, fogColor, fog * uFog.w), color.a);
	}

	if (color.w == 0.0f && (iFlags & TF_NO_TEXTURE) == 0) discard; // A hole

	if ((iFlags & TF_HIGHLIGHT)  != 0) color = color * 1.2; // Highlight
	if ((iFlags & TF_RED_TINT)   != 0) color = vec4(color.x * 1.5f + 0.3f, color.yzw);         // Red tint
	if ((iFlags & TF_GREEN_TINT) != 0) color = vec4(color.x, color.y * 1.5f + 0.3f, color.zw); // Green tint
	if ((iFlags & TF_BLUE_TINT)  != 0) color = vec4(color.xy, color.z * 1.5f + 0.3f, color.w); // Blue tint
	if ((iFlags & TF_TRANSPARENT) != 0 && (iFlags & TF_MASKED) == 0) color = vec4(color.xyz, color.w * 0.5f); // Transparent
	if ((iFlags & TF_NO_TEXTURE) != 0) {
		if ((iFlags & TF_TEXTURE_TYPE_MASK) == TF_TEXTURE_TYPE_FLOOR)
			color = vec4(floorLayer / 255.0f, floorLayer / 255.0f, floorLayer / 255.0f, 1.0f);
		else if ((iFlags & TF_TEXTURE_TYPE_MASK) == TF_TEXTURE_TYPE_CEILING)
			color = vec4(ceilingLayer / 255.0f, ceilingLayer / 255.0f, ceilingLayer / 255.0f, 1.0f);
		else // TF_TEXTURE_TYPE_WALL
			color = vec4(wallLayer / 255.0f, wallLayer / 255.0f, wallLayer / 255.0f, 1.0f);
	}

	if ((uEngineFlags & EF_RENDER_DEPTH) != 0)
		color = DepthToColor(gl_FragCoord.z);

	if ((uEngineFlags & EF_SHOW_BOUNDING_BOXES) != 0)
	{
		color =
			mix(color,
				vec4((2*color.xyz + vec3(1.0f)) * 0.333f, 1.0f),
				max(smoothstep(0.47, 0.5, abs(iTexCoords.x-0.5f)),
					smoothstep(0.47, 0.5, abs(iTexCoords.y-0.5f))));
	}

	// Tells the shader for the whole picture that there is water, see FullscreenQuadSF.frag
	if (isWater && Option(EF_X_MIRROR) && color.a > 0.5f)
		color.a = 250.0f / 255.0f;

	oColor = color;
}

