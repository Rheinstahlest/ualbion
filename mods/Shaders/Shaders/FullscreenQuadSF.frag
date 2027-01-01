#include "FullscreenQuadSF.h.frag"

// Optional effects over the picture of the world, all off by default. See PostEffectManager.cs
#define FX_BLOOM   1
#define FX_MOOD    2
#define FX_MIRROR  4
#define FX_MIST    8
#define FX_DUST    16
#define FX_SMOKE   32
#define FX_RAIN    64
#define FX_HAZE    128
#define FX_MONITOR 256
#define FX_3D      512
#define FX_OUTSIDE 1024
#define FX_LIGHT   2048
#define FX_LIGHT2  4096 // The new light, see LightFieldRenderer.cs
#define FX_BRIGHT  8192 // The three steps of the glow, see BrightParts
#define FX_BLUR_X  16384
#define FX_BLUR_Y  32768

int fx() { return int(uEffects + 0.5f); }
bool Has(int flag) { return (fx() & flag) != 0; }

vec4 Src(vec2 uv)
{
	return textureLod(sampler2D(uTexture, uSampler), clamp(uv, vec2(0.0f), vec2(1.0f)), 0.0f); //! return vec4(1);
}

float Luma(vec3 c) { return dot(c, vec3(0.299f, 0.587f, 0.114f)); }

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

float Cloudy(vec2 p) { return Noise(p) * 0.55f + Noise(p * 2.1f + 5.0f) * 0.3f + Noise(p * 4.3f + 9.0f) * 0.15f; }

// What the shaders have written into the alpha channel, never mixed with the neighbours
float Material(vec2 uv)
{
	ivec2 size = ivec2(uSize.xy);
	return texelFetch(sampler2D(uTexture, uSampler), clamp(ivec2(uv * uSize.xy), ivec2(0), size - 1), 0).a; //! return 1.0f;
}

bool IsFigure(float alpha) { return alpha > 0.945f && alpha < 0.961f; }

// The shaders of the ground write this into the alpha channel where it mirrors: 250/255 = water
bool IsMirror(float alpha) { return alpha > 0.9706f && alpha < 0.992f; }

// 247/255 = the shallow water in the houses. It doesn't mirror, but one sees the ground through it.
bool IsShallow(float alpha) { return alpha > 0.966f && alpha <= 0.9706f; }

// 246/255 = the stones of the big fountain. The water covers them up to FloodLevel, otherwise the basin looks half empty.
bool IsStone(float alpha) { return alpha > 0.9625f && alpha <= 0.966f; }
const float FloodLevel = 13.0f; // Pixels of the map. 0 = only the water that is painted

// The slope of the shallow water: waves that run in all directions with the speed that real water gives them (long ones are
// faster than short ones), so there is no current. world in pixels of the map
vec2 ShallowSlope(vec2 world)
{
	vec2 slope = vec2(0.0f);
	for (int i = 0; i < 9; i++)
	{
		float n = float(i), angle = n * 2.39996f + 0.4f;
		vec2 d = vec2(cos(angle), sin(angle));
		float k = 0.17f + 0.050f * n; // Size
		float speed = 1.4f * sqrt(k * (1.0f - exp(-9.0f * k)));
		slope += d * cos(dot(world, d) * k - speed * uSeconds + n * 1.9f) * (1.0f - 0.06f * n);
	}
	return slope * 0.24f;
}

// The simulated surface, see WaterSimulation.cs: slope to the right and down, current to the right and down. Only on flat maps
vec4 WaterSurface(vec2 world)
{
	if (uDepthInfo.z < 0.5f) return vec4(0.0f);
	vec2 size = 1.0f / uDepthInfo.xy * 0.5f, p = world * 0.5f - 0.5f; // Cells of two pixels
	vec2 c = floor(p), t = p - c;
	t = t * t * (3.0f - 2.0f * t);
	vec4 sum = vec4(0.0f);
	for (int i = 0; i < 4; i++)
	{
		ivec2 o = ivec2(i & 1, i >> 1);
		vec4 s = texelFetch(sampler2D(uDepth, uSampler), clamp(ivec2(c) + o, ivec2(0), ivec2(size + 0.5f) - 1), 0); //! vec4 s = vec4(0.5f);
		sum += (s * 255.0f - 128.0f) / 127.0f * (o.x == 1 ? t.x : 1.0f - t.x) * (o.y == 1 ? t.y : 1.0f - t.y);
	}
	return sum;
}

// Fine streaks that the current carries along. Two layers fade into each other, so that they never get too long.
float CurrentStreaks(vec2 world, vec2 current)
{
	float strength = length(current);
	if (strength < 0.08f) return 0.0f;
	vec2 along = current / strength, across = vec2(-along.y, along.x);
	float result = 0.0f;
	for (int i = 0; i < 2; i++)
	{
		float phase = fract(uSeconds * 0.22f + 0.5f * float(i));
		vec2 p = world - along * strength * 26.0f * (phase - 0.5f);
		float n = Noise(vec2(dot(p, along) * 0.16f, dot(p, across) * 0.75f) + 17.0f * float(i));
		result += (n - 0.5f) * (1.0f - abs(2.0f * phase - 1.0f));
	}
	return result * min(1.0f, strength * 1.4f);
}

// Light that the waves gather on the ground: a net of bright lines that never repeats and has no direction
float ShallowNet(vec2 world)
{
	world += 26.0f * vec2(Noise(world * 0.030f), Noise(world * 0.030f + 31.0f)); // Otherwise the pattern repeats every 30 pixels
	vec2 p = world * 0.21f, q = p;
	float sum = 0.0f;
	for (int i = 0; i < 5; i++)
	{
		float t = (uSeconds * 0.19f + 40.0f) * (1.0f - 3.2f / float(i + 2));
		q = p + vec2(cos(t - q.x) + sin(t + q.y), sin(t - q.y) + cos(t + q.x));
		sum += 1.0f / max(0.02f, length(vec2(sin(q.x + t), cos(q.y + t))));
	}
	float net = clamp(sum * 0.2f / 4.2f, 0.0f, 1.0f);
	return net * sqrt(net);
}

// Single pixels that are painted dark in the water belong to it too
bool InShallow(vec2 uv, vec2 onePixel)
{
	float alpha = Material(uv);
	if (IsShallow(alpha) || IsStone(alpha)) return true;
	if (IsFigure(alpha)) return false;
	vec2 dx = vec2(onePixel.x * 2.0f, 0.0f), dy = vec2(0.0f, onePixel.y * 2.0f);
	return IsShallow(Material(uv - dx)) && IsShallow(Material(uv + dx)) || IsShallow(Material(uv - dy)) && IsShallow(Material(uv + dy));
}

// The colour under the surface at a place: a little softer than painted, because one looks through water
vec3 ShallowGround(vec2 uv, vec2 onePixel, float blur, vec3 fallback)
{
	vec4 sum = vec4(0.0f);
	for (int i = 0; i < 9; i++)
	{
		vec2 o = vec2(float(uint(i) % 3U), float(uint(i) / 3U)) - 1.0f, at = uv + o * onePixel * blur;
		float w = (o.x == 0.0f ? 2.0f : 1.0f) * (o.y == 0.0f ? 2.0f : 1.0f);
		if (IsShallow(Material(at)) || IsStone(Material(at))) sum += vec4(Src(at).rgb, 1.0f) * w;
	}
	return sum.a > 0.0f ? sum.rgb / sum.a : fallback;
}

// How far it is to the edge, 0 = at the edge, 1 = 12 pixels away or more. The ground is hollow like a bowl.
float ShallowDepth(vec2 uv, vec2 onePixel)
{
	float sum = 0.0f;
	for (int i = 0; i < 28; i++)
	{
		float angle = float(i) * 2.39996f, r = 12.0f * sqrt((float(i) + 0.5f) / 28.0f);
		sum += InShallow(uv + vec2(cos(angle), sin(angle)) * onePixel * r, onePixel) ? 1.0f : 0.0f;
	}
	return smoothstep(0.40f, 1.0f, sum / 28.0f);
}

// The channels are narrow and shallow, one sees their stones. The basins are wide and deep. 0 = channel, 1 = middle of a basin.
// Goes over softly where a channel runs into a basin.
float BasinDepth(vec2 uv, vec2 onePixel)
{
	float sum = 0.0f;
	for (int i = 0; i < 32; i++)
	{
		float angle = float(i) * 2.39996f, r = 8.0f + 17.0f * sqrt((float(i) + 0.5f) / 32.0f);
		sum += InShallow(uv + vec2(cos(angle), sin(angle)) * onePixel * r, onePixel) ? 1.0f : 0.0f;
	}
	return smoothstep(0.42f, 0.90f, sum / 32.0f);
}

// Edges, bridges and gates throw a soft shadow on the water below them
float ShallowShadow(vec2 uv, vec2 onePixel)
{
	float sum = 0.0f;
	for (int i = 0; i < 6; i++)
	{
		vec2 at = uv - vec2(0.45f, 1.0f) * (1.2f + 1.3f * float(i)) * onePixel;
		// Something thin is only painted on the water
		if (!InShallow(at, onePixel) && !InShallow(at - vec2(0.9f, 2.0f) * onePixel, onePixel)) { sum = 1.0f - float(i) / 6.0f; break; }
	}
	return sum;
}

// How far a stone of the fountain is away from the water, without going over the golden edge
float WayToWater(vec2 uv, vec2 onePixel)
{
	float best = 99.0f;
	for (int i = 0; i < 16; i++)
	{
		float angle = float(i) * 0.3926991f;
		vec2 d = vec2(cos(angle), sin(angle)) * onePixel;
		for (float r = 1.5f; r < min(best, FloodLevel + 3.0f); r += 1.5f)
		{
			float alpha = Material(uv + d * r);
			if (IsShallow(alpha)) { best = r; break; }
			if (!IsStone(alpha) && r > 3.0f) break;
		}
	}
	return best;
}

vec3 ShallowWater(vec3 color, vec2 uv, vec2 world, vec2 slope, float basin);
float WallDistance(vec2 uv);

vec3 MirroredLight(vec3 color, vec2 world);

// The things that stand on the bank, upside down. Goes up until the water ends, there is the line where they are mirrored.
vec3 Mirror(vec3 color, vec2 uv)
{
	const int steps = 72;
	float size = 1.0f / 150.0f;
	float top = Has(FX_3D) ? max(0.0f, uLens.y - 0.02f) : 0.0f;
	float y = uv.y;
	int i = 0;
	for (; i < steps; i++)
	{
		y -= size;
		if (y < top) return color;
		if (!IsMirror(Material(vec2(uv.x, y)))) break;
	}
	if (i == steps) return color;

	for (int k = 0; k < 5; k++) // Find the exact line
	{
		size *= 0.5f;
		y += IsMirror(Material(vec2(uv.x, y))) ? -size : size;
	}

	float depth = uv.y - y;
	float wave = sin(uv.y * 210.0f + uSeconds * 2.3f) * 0.6f + sin(uv.y * 87.0f - uSeconds * 1.7f + uv.x * 23.0f) * 0.4f;
	float strength = Has(FX_3D) ? clamp(depth * 14.0f, 0.15f, 1.0f) : clamp(depth * 9.0f, 0.1f, 1.0f);
	vec2 at = vec2(uv.x + wave * 0.0032f * strength, y - depth * (Has(FX_3D) ? 1.0f : 0.9f));
	if (at.y < 0.0f) return color;

	vec4 seen = Src(at);
	if (IsMirror(seen.a)) return color;
	vec3 blurred = (seen.rgb * 2.0f + Src(at + vec2(uSize.z * 1.5f, 0.0f)).rgb + Src(at - vec2(uSize.z * 1.5f, 0.0f)).rgb) * 0.25f;
	float amount = Has(FX_3D)
		? mix(0.50f, 0.20f, clamp((uv.y - uLens.y) * 2.2f, 0.0f, 1.0f))
		: 0.42f * (1.0f - clamp(depth * 3.5f, 0.0f, 1.0f));
	if (Has(FX_LIGHT)) blurred = MirroredLight(blurred, uWorld.xy + at * uWorld.zw); // color has the light of the water already
	return mix(color, blurred * vec3(0.55f, 0.80f, 0.98f) + color * 0.30f, amount); // The water keeps its colour
}

// The mirror picture in the dungeons and cities: follow the mirrored ray until it hits something. Everything is in tiles.
// Only what is on the screen can be found. The water has no distance of its own in uDepth, but it always lies at the height 0.
vec3 Mirror3D(vec3 color, vec2 uv)
{
	float pitch = uWorld.w, cp = cos(pitch), sp = sin(pitch);
	float middle = uLens.y - (pitch == 0.0f ? 0.0f : tan(pitch) / uLens.w);
	float up = (middle - uv.y) * uLens.w, side = (uv.x * 2.0f - 1.0f) * uLens.z;
	vec3 ray = vec3(side, up * cp + sp, cp - up * sp); // To the right, up, ahead
	if (ray.y > -0.002f) return color;
	vec3 start = ray * (uWorld.y / -ray.y); // Relative to the eye

	float s = sin(uLens.x), c = cos(uLens.x);
	vec2 ground = uWorld.xz + vec2(start.z * s + start.x * c, start.x * s - start.z * c);
	float calm = 1.0f / (1.0f + 0.12f * length(start));
	float bend = 1.4f * Noise(ground * 0.8f);
	vec2 wave = vec2(cos(dot(ground, vec2(0.83f, 0.56f)) * 6.0f - 1.3f * uSeconds + bend) + 0.7f * cos(dot(ground, vec2(0.98f, -0.20f)) * 17.0f - 2.3f * uSeconds),
		cos(dot(ground, vec2(-0.35f, 0.94f)) * 8.7f - 1.6f * uSeconds + 2.0f * bend) + 0.6f * cos(dot(ground, vec2(0.30f, 0.95f)) * 27.0f - 2.9f * uSeconds)) * calm;
	float straight = length(ray);
	float facing = -ray.y / straight;
	vec3 mirrored = vec3(ray.x + wave.x * 0.018f * straight, -ray.y * (1.0f + 0.16f * wave.y), ray.z);

	const int steps = 28;
	vec2 at = uv;
	float unit = uWorld.y / -ray.y, before = 0.0f, ahead = 0.0f, lastAhead = start.z * cp + start.y * sp;
	bool isHit = false;
	for (int i = 1; i <= steps; i++)
	{
		float k = 1.0f - 1.98f * float(i) / float(steps); // Even steps on the screen, not in the room
		float t = unit * (1.0f - k) / (1.0f + k);
		vec3 p = start + mirrored * t;
		ahead = p.z * cp + p.y * sp;
		if (ahead < 0.05f) return color;
		at = vec2(0.5f + 0.5f * p.x / ahead / uLens.z, middle - (p.y * cp - p.z * sp) / ahead / uLens.w);
		if (at.x < 0.0f || at.x > 1.0f || at.y < 0.0f) return color;
		float seen = WallDistance(at);
		if (seen < ahead && seen > lastAhead - 0.25f)
		{
			float low = before, high = t;
			for (int n = 0; n < 6; n++) // Find the exact place
			{
				t = (low + high) * 0.5f;
				p = start + mirrored * t;
				ahead = p.z * cp + p.y * sp;
				at = vec2(0.5f + 0.5f * p.x / ahead / uLens.z, middle - (p.y * cp - p.z * sp) / ahead / uLens.w);
				if (WallDistance(at) < ahead) high = t; else low = t;
			}
			before = high;
			isHit = true;
			break;
		}
		before = t;
		lastAhead = ahead;
	}
	if (!isHit && at.y > uLens.y - 0.004f) return color;

	float soft = clamp(before * 0.25f, 0.4f, 3.0f); // The further away the thing is from its mirror picture, the more it gets blurred
	vec2 dx = vec2(uSize.z * soft, 0.0f), dy = vec2(0.0f, uSize.w * soft * 2.5f);
	vec3 picture = (Src(at).rgb * 2.0f + Src(at + dx).rgb + Src(at - dx).rgb + Src(at + dy).rgb + Src(at - dy).rgb) / 6.0f;
	float amount = 0.06f + 0.66f * pow(1.0f - clamp(facing * (1.0f + 0.25f * wave.y), 0.0f, 1.0f), 4.0f);
	float edge = smoothstep(0.0f, 0.04f, min(at.y, min(at.x, 1.0f - at.x))); // No hard end where the screen ends
	return mix(color, picture * vec3(0.80f, 0.93f, 1.0f), amount * edge);
}

vec4 LightTexel(ivec2 at)
{
	return texelFetch(sampler2D(uLight, uSampler), at, 0); //! return vec4(1);
}

// The light at a place of the map (rgb) and how much of its glow is shown there
vec4 LightAt(vec2 world, out vec2 direction)
{
	vec2 p = clamp((world - uLightArea.xy) / uLightInfo.x, vec2(0.5f), uLightArea.zw - 0.5f) - 0.5f;
	ivec2 c = ivec2(floor(p)), last = ivec2(uLightArea.zw) - 1;
	vec2 t = p - vec2(c);
	vec4 result = vec4(0.0f);
	direction = vec2(0.0f);
	for (int i = 0; i < 4; i++)
	{
		ivec2 o = ivec2(i & 1, i >> 1), at = min(c + o, last);
		float w = (o.x == 1 ? t.x : 1.0f - t.x) * (o.y == 1 ? t.y : 1.0f - t.y);
		if (Has(FX_LIGHT2))
		{
			vec4 light = LightTexel(at), flow = LightTexel(at + ivec2(0, int(uLightArea.w)));
			result += w * vec4(light.rgb, flow.b);
			direction += w * flow.rg;
			continue;
		}
		vec4 a = LightTexel(at), b = LightTexel(at + ivec2(0, 256));
		result += w * vec4(a.rgb * a.a / max(0.004f, 1.0f - a.a), b.b);
		direction += w * (b.rg * 2.0f - 1.0f);
	}
	return result;
}

// The new light: what a white wall would look like in it. Dark places are a bit cooler, like for the eye at night.
vec3 Tone(vec3 light)
{
	float peak = max(light.r, max(light.g, light.b));
	float bright = 1.0f - exp(-1.4f * peak);
	vec3 hue = peak > 0.0001f ? light / peak : vec3(1.0f);
	hue = mix(vec3(1.0f), hue / max(0.35f, Luma(hue)), 0.50f); // How much of the colour of a fire is seen on the walls
	return mix(vec3(0.38f, 0.40f, 0.46f), 1.08f * hue, bright); // First colour: places without any light
}

// Puts the light on a colour: first the darkness, then the glow
vec3 PutLight(vec3 color, vec3 light, float glowPart, float haze)
{
	float peak = max(light.r, max(light.g, light.b));
	if (Has(FX_LIGHT2)) // uLightInfo.w = how much of it can be seen in the air. Squared, so that it stays close to the flames
	{
		float inAir = 1.0f - exp(-peak);
		return color * Tone(light) + light / max(1.0f, peak) * inAir * inAir * uLightInfo.w * 0.60f * (0.4f + 0.6f * glowPart) * haze;
	}
	float bright = 1.0f - exp(-peak);
	vec3 hue = peak > 0.001f ? light / peak : vec3(0.0f);
	float dark = uLightInfo.y * (1.0f - bright) * (1.0f - bright);
	float glow = 0.34f * glowPart * bright * bright;
	vec3 veil = mix(color * (1.0f - dark), hue, glow);
	vec3 shaded = color * (1.0f - dark) * (1.0f + 2.2f * glow * hue);
	return mix(shaded, veil, haze);
}

// What is mirrored has the light of the place where it stands, not the light of the water
vec3 MirroredLight(vec3 color, vec2 world)
{
	vec2 unused;
	return PutLight(color, LightAt(world, unused).rgb, 1.0f, 0.35f);
}

// The basins and channels in the houses: color = the ground with its light
vec3 ShallowWater(vec3 color, vec2 uv, vec2 world, vec2 slope, float basin)
{
	vec2 onePixel = 1.0f / uWorld.zw, direction = vec2(-0.6f, -0.8f);
	vec3 light = vec3(0.8f);
	if (Has(FX_LIGHT))
	{
		light = LightAt(world, direction).rgb;
		light /= 1.0f + max(light.r, max(light.g, light.b)); // 0..1
	}
	float depth = ShallowDepth(uv, onePixel);

	// Water swallows red first, and there is more of it in the middle
	color *= mix(vec3(1.06f, 1.04f, 1.0f), mix(vec3(0.60f, 0.78f, 0.88f), vec3(0.56f, 0.84f, 0.96f), basin), depth);
	color *= 1.0f + mix(0.40f, 0.66f, basin) * ShallowNet(world + slope * 1.5f) * (0.35f + 0.65f * depth);
	color *= 1.0f - 0.45f * ShallowShadow(uv, onePixel);

	// The edge above is mirrored in it, bent by the waves
	float way = 0.0f;
	for (float i = 1.0f; i <= 13.0f; i += 1.0f)
	{
		way = i;
		if (!InShallow(uv - vec2(0.0f, i) * onePixel, onePixel)) break;
	}
	for (float s = 0.5f; s > 0.1f; s *= 0.5f) // The exact line, otherwise it gets stripes
		way += InShallow(uv - vec2(0.0f, way) * onePixel, onePixel) ? s : -s;
	if (way < 13.0f)
	{
		vec2 at = uv + vec2(slope.x * (0.6f + 0.22f * way), -2.0f * way - 0.5f + slope.y * 0.8f) * onePixel;
		vec4 sum = vec4(0.0f);
		for (int i = 0; i < 9; i++) // Only what stands at the edge, not the water itself
		{
			vec2 o = (vec2(float(uint(i) % 3U), float(uint(i) / 3U)) - 1.0f) * onePixel * 1.2f;
			if (!InShallow(at + o, onePixel)) sum += vec4(Src(at + o).rgb, 1.0f);
		}
		if (sum.a > 0.0f && at.y > 0.0f)
		{
			vec3 picture = sum.rgb / sum.a;
			if (Has(FX_LIGHT)) picture = MirroredLight(picture, uWorld.xy + at * uWorld.zw);
			color = mix(color, picture * vec3(0.72f, 0.92f, 1.0f), 0.40f * (1.0f - way / 13.0f) * sum.a / 9.0f);
		}
	}

	// Where a wave turns to the light it glitters
	float toLight = dot(slope, direction / max(0.001f, length(direction)));
	return color + light * vec3(0.85f, 0.95f, 1.0f) * 0.14f * smoothstep(0.60f, 1.5f, toLight);
}

// Where a channel runs into a basin its water has to get over the purple edge and down the wall. Without it the edge looked like a dam.
vec3 Overflow(vec3 color, vec2 uv, vec2 world)
{
	vec2 onePixel = 1.0f / uWorld.zw;
	float part = 0.0f, fall = 0.0f;
	for (int i = 0; i < 3; i++) // Soft at the sides
	{
		vec2 at = uv + vec2((float(i) - 1.0f) * 1.5f, 0.0f) * onePixel;
		float up = 0.0f, down = 0.0f;
		for (float y = 1.0f; y <= 24.0f && up == 0.0f; y += 1.0f) if (IsShallow(Material(at - vec2(0.0f, y) * onePixel))) up = y;
		if (up == 0.0f) continue;
		for (float y = 1.0f; y <= 24.0f && down == 0.0f; y += 1.0f) if (IsShallow(Material(at + vec2(0.0f, y) * onePixel))) down = y;
		if (down == 0.0f || up + down > 28.0f) continue;
		float purple = 0.0f; // Only the basins have purple edges, just below the water of the channel
		for (float y = 0.5f; y < 7.0f; y += 1.0f)
		{
			vec3 edge = Src(at - vec2(0.0f, up - y) * onePixel).rgb;
			if (edge.b > 1.06f * edge.g && edge.r > 1.02f * edge.g) purple += 1.0f;
		}
		if (purple < 1.0f) continue;
		vec2 above = at - vec2(0.0f, up + 6.0f) * onePixel, wide = vec2(17.0f, 0.0f) * onePixel;
		if (IsShallow(Material(above - wide)) || IsShallow(Material(above + wide))) continue; // A bay of the basin itself, not a channel
		part += 1.0f / 3.0f;
		fall = up / (up + down);
	}
	if (part <= 0.0f) return color;
	float streaks = Noise(vec2(world.x * 0.85f, world.y * 0.16f - uSeconds * 1.0f)) * 0.65f + Noise(vec2(world.x * 1.9f, world.y * 0.30f - uSeconds * 1.5f)) * 0.35f;
	float bright = Luma(color);
	vec3 film = color * vec3(0.42f, 0.70f, 0.82f) + bright * vec3(0.10f, 0.34f, 0.42f) * (0.35f + 1.3f * streaks);
	film += bright * vec3(0.55f, 0.75f, 0.80f) * smoothstep(0.70f, 1.0f, fall) * streaks; // A little foam below
	return mix(color, film, 0.88f * part);
}

// How bright the air is here, for everything that floats: smoke, mist and dust
vec3 AirLight(vec2 world)
{
	if (!Has(FX_LIGHT)) return vec3(1.0f);
	vec2 unused;
	vec3 light = LightAt(world, unused).rgb;
	if (Has(FX_LIGHT2)) return Tone(light) + 0.5f * light / (1.0f + max(light.r, max(light.g, light.b)));
	float peak = max(light.r, max(light.g, light.b));
	float bright = 1.0f - exp(-peak);
	return mix(vec3(1.0f - uLightInfo.y), vec3(1.0f), bright) + (peak > 0.001f ? light / peak : vec3(0.0f)) * bright * 0.45f;
}

vec3 Lit(vec3 color, vec2 uv, vec2 world)
{
	vec2 onePixel = 1.0f / uWorld.zw; // of the map
	float alpha = Material(uv);
	float flicker = uLightInfo.w > 0.5f && !Has(FX_LIGHT2) ? 0.96f + 0.04f * sin(uSeconds * 9.0f) * sin(uSeconds * 5.3f) : 1.0f;
	vec2 direction;
	if (IsFigure(alpha))
	{
		// A figure stands in the light of its feet, and the side that looks to the light is brighter
		float feet = 0.0f, head = 0.0f, left = 0.0f, right = 0.0f;
		for (float i = 2.0f; i <= 50.0f; i += 2.0f) { if (!IsFigure(Material(uv + vec2(0.0f, i) * onePixel))) break; feet = i; }
		for (float i = 2.0f; i <= 12.0f; i += 2.0f) { if (!IsFigure(Material(uv - vec2(0.0f, i) * onePixel))) break; head = i; }
		for (float i = 1.0f; i <= 14.0f; i += 1.0f) { if (!IsFigure(Material(uv - vec2(i, 0.0f) * onePixel))) break; left = i; }
		for (float i = 1.0f; i <= 14.0f; i += 1.0f) { if (!IsFigure(Material(uv + vec2(i, 0.0f) * onePixel))) break; right = i; }
		float side = (left - right) / max(1.0f, left + right);
		vec2 ground = world + vec2((right - left) * 0.5f, feet - 3.0f);
		vec3 around = vec3(0.0f);
		for (int i = 0; i < 6; i++) // The body holds back the light where it stands, so look beside it
		{
			float angle = float(i) * 1.0471976f + 0.5f;
			around += LightAt(ground + vec2(cos(angle), sin(angle)) * uLightInfo.x * 3.0f, direction).rgb;
		}
		around /= 6.0f;
		vec2 facing = normalize(vec2(side, 0.55f - 1.2f * (1.0f - head / 12.0f)) + 0.0001f);
		vec3 facingLight = LightAt(ground + facing * uLightInfo.x * 4.0f, direction).rgb;
		return PutLight(color, (around * 0.55f + facingLight * 0.60f) * flicker, 1.0f, 0.35f);
	}

	vec4 light = LightAt(world, direction);
	if (uLightInfo.z > 0.0f && !IsMirror(alpha) && !IsShallow(alpha))
	{
		// The brightness of the graphics is used as their height
		float here = Luma(color);
		vec4 around = vec4(here);
		vec2 dx = vec2(onePixel.x, 0.0f), dy = vec2(0.0f, onePixel.y);
		if (!IsFigure(Material(uv - dx))) around.x = Luma(Src(uv - dx).rgb);
		if (!IsFigure(Material(uv + dx))) around.y = Luma(Src(uv + dx).rgb);
		if (!IsFigure(Material(uv - dy))) around.z = Luma(Src(uv - dy).rgb);
		if (!IsFigure(Material(uv + dy))) around.w = Luma(Src(uv + dy).rgb);
		float facing = dot(vec2(around.x - around.y, around.z - around.w), direction); // > 0: this side looks at the light
		float bright = max(color.r, max(color.g, color.b)), low = min(color.r, min(color.g, color.b));
		float grey = bright <= 0.0f ? 0.0f : 1.0f - clamp(((bright - low) / bright - 0.15f) / 0.5f, 0.0f, 1.0f);
		float metal = grey * clamp((bright - 0.12f) / 0.4f, 0.0f, 1.0f) * uLightInfo.z;
		float shine = clamp(facing * 5.0f, 0.0f, 1.0f);
		light.rgb *= 1.0f + clamp(2.6f * facing, -0.6f, 0.8f) + 1.5f * metal * shine * shine;
	}
	return PutLight(color, light.rgb * flicker, light.a * (IsShallow(alpha) ? 0.5f : 1.0f), 1.0f); // The ground of the water has to be seen
}

// The glow of bright things is calculated in a small picture (a quarter of the width and height) in three steps:
// 1. what is bright enough, 2. blurred to the sides, 3. blurred up and down. Then it is laid over the big picture.
const float BloomRange = 0.5f; // Values up to 2 have to fit into the small picture

vec3 BrightParts(vec2 uv, vec2 size) // size = one pixel of the small picture
{
	vec3 air = Has(FX_LIGHT) ? AirLight(uWorld.xy + uv * uWorld.zw) : vec3(1.0f);
	vec3 sum = vec3(0.0f);
	for (int i = 0; i < 16; i++)
	{
		vec3 c = Src(uv + (vec2(i & 3, i >> 2) - 1.5f) * 0.25f * size).rgb * air;
		sum += c * smoothstep(0.62f, 1.0f, max(c.r, max(c.g, c.b)));
	}
	return sum / 16.0f * BloomRange;
}

vec3 Blur(vec2 uv, vec2 way) // Two pixels with every look, because the graphics card mixes neighbours for free
{
	float sigma = uSize.y * 0.01526f, reach = max(1.0f, uSize.y * 0.032f);
	vec3 sum = Src(uv).rgb;
	float total = 1.0f;
	for (int i = 0; i < 12; i++)
	{
		float a = float(i * 2 + 1), b = a + 1.0f;
		if (a > reach) break;
		float wa = exp(-a * a / (2.0f * sigma * sigma)), wb = exp(-b * b / (2.0f * sigma * sigma));
		float w = wa + wb;
		if (w < 0.0001f) break;
		vec2 offset = way * (a * wa + b * wb) / w;
		sum += (Src(uv + offset).rgb + Src(uv - offset).rgb) * w;
		total += 2.0f * w;
	}
	return sum / total;
}

vec3 Bloom(vec2 uv) { return textureLod(sampler2D(uBloom, uSampler), clamp(uv, vec2(0.002f), vec2(0.998f)), 0.0f).rgb / BloomRange; } //! vec3 Bloom(vec2 uv) { return vec3(0); }

vec3 Mood(vec3 c)
{
	float l = Luma(c);
	c = mix(vec3(l), c, 1.14f);
	c = mix(c, c * c * (3.0f - 2.0f * c), 0.2f); // A bit more contrast
	vec3 shadow = vec3(0.96f, 1.0f, 1.07f), light = vec3(1.05f, 1.01f, 0.94f);
	if (uAmounts.z > 1.5f) { shadow = vec3(0.92f, 0.98f, 1.12f); light = vec3(1.08f, 1.0f, 0.88f); } // Dungeon
	else if (uAmounts.z > 0.5f) { shadow = vec3(1.05f, 0.98f, 0.95f); light = vec3(1.08f, 1.02f, 0.90f); } // Desert
	float dusk = 4.0f * uNight * (1.0f - uNight) * (Has(FX_OUTSIDE) ? 1.0f : 0.0f);
	light = mix(light, vec3(1.16f, 0.96f, 0.80f), dusk);
	shadow = mix(shadow, vec3(0.96f, 0.92f, 1.12f), dusk);
	return c * mix(shadow, light, smoothstep(0.1f, 0.75f, l));
}

// The direction of a column of the picture in the world
float ViewAngle(float x) { return uLens.x + atan((x * 2.0f - 1.0f) * uLens.z); }

vec3 Mist(vec3 color, vec3 air, vec2 uv, vec2 world)
{
	float amount;
	if (Has(FX_3D))
	{
		float band = exp(-abs(uv.y - uLens.y - 0.03f) * 7.0f);
		float x = ViewAngle(uv.x); // Around in a circle, so that there is no seam
		amount = band * Cloudy(vec2(cos(x), sin(x)) * 3.0f + 50.0f + vec2(uSeconds * 0.03f, (uv.y - uLens.y) * 5.0f - uSeconds * 0.02f)) * 0.75f;
	}
	else
	{
		vec2 p = world / vec2(150.0f, 95.0f);
		float a = Cloudy(p + vec2(uSeconds * 0.035f, uSeconds * 0.011f)), b = Cloudy(p * 1.7f - vec2(uSeconds * 0.022f, 0.0f) + 20.0f);
		amount = smoothstep(0.35f, 0.85f, a * 0.6f + b * 0.4f) * 0.62f;
	}
	vec3 mist = mix(vec3(0.74f, 0.80f, 0.80f), vec3(0.20f, 0.27f, 0.40f), Has(FX_OUTSIDE) ? uNight : 0.55f);
	if (Has(FX_3D) && !Has(FX_OUTSIDE)) amount *= clamp(Luma(color) * 5.0f, 0.0f, 1.0f); // Without light nobody sees the mist
	return mix(color, mist * air, clamp(amount * uAmounts.y, 0.0f, 0.7f));
}

vec3 FireFlies(vec2 world) // Outside at night
{
	vec3 result = vec3(0.0f);
	vec2 base = floor(world / 52.0f);
	for (int y = -1; y <= 1; y++)
	for (int x = -1; x <= 1; x++)
	{
		vec2 cell = base + vec2(x, y);
		float h = Hash(cell);
		if (h > 0.42f) continue;
		float t = uSeconds * (0.25f + h) + h * 90.0f;
		vec2 at = (cell + 0.5f + 0.42f * vec2(sin(t * 1.3f) + 0.4f * sin(t * 2.9f), cos(t * 1.7f) * 0.8f)) * 52.0f;
		float d = length(world - at);
		float pulse = smoothstep(0.1f, 0.9f, 0.5f + 0.5f * sin(uSeconds * 1.9f + h * 40.0f));
		result += pulse * (vec3(0.85f, 1.0f, 0.45f) * smoothstep(1.3f, 0.3f, d) + vec3(0.32f, 0.42f, 0.10f) * exp(-d * d / 34.0f));
	}
	return result;
}

float Motes(vec2 world) // Dust in the air of the houses. Every grain floats around its own place on the map
{
	float result = 0.0f;
	for (int layer = 0; layer < 3; layer++)
	{
		float size = 27.0f - 7.0f * float(layer);
		vec2 cell = floor(world / size + 37.0f * float(layer));
		float h = Hash(cell + 3.0f);
		if (h > 0.30f) continue;
		vec2 at = (cell - 37.0f * float(layer) + 0.5f + 0.3f * vec2(sin(uSeconds * 0.4f + h * 60.0f), cos(uSeconds * 0.3f + h * 80.0f))) * size;
		result += smoothstep(1.05f, 0.25f, length(world - at)) * (0.35f + 0.65f * abs(sin(uSeconds * 0.6f + h * 50.0f)));
	}
	return result;
}

float WallDistance(vec2 uv) // In tiles, straight ahead
{
	ivec2 size = ivec2(uSize.xy);
	float depth = texelFetch(sampler2D(uDepth, uSampler), clamp(ivec2(uv * uSize.xy), ivec2(0), size - 1), 0).r; //! float depth = 1.0f;
	float d = (depth - uDepthInfo.x) / uDepthInfo.y; // 1 / distance
	return d > 0.0001f ? 1.0f / d : 10000.0f;
}

float Motes3D(vec2 uv) // The same in the dungeons: grains in the room, you can walk past them
{
	float pitch = uWorld.w;
	float up = (uLens.y - (pitch == 0.0f ? 0.0f : tan(pitch) / uLens.w) - uv.y) * uLens.w;
	float side = (uv.x * 2.0f - 1.0f) * uLens.z;
	float ahead = cos(pitch) - up * sin(pitch);
	up = up * cos(pitch) + sin(pitch);
	float s = sin(uLens.x), c = cos(uLens.x);
	vec3 ray = normalize(vec3(ahead * s + side * c, up, side * s - ahead * c));

	const float size = 0.34f; // tiles
	// Nothing floats behind the walls
	float wall = WallDistance(uv) / size / max(0.01f, ray.x * cos(pitch) * s + ray.y * sin(pitch) - ray.z * cos(pitch) * c);
	vec3 origin = uWorld.xyz / size;
	vec3 cell = floor(origin);
	vec3 way = vec3(ray.x < 0.0f ? -1.0f : 1.0f, ray.y < 0.0f ? -1.0f : 1.0f, ray.z < 0.0f ? -1.0f : 1.0f);
	vec3 delta = 1.0f / max(abs(ray), vec3(0.00001f));
	vec3 next = (way * (cell - origin) + way * 0.5f + 0.5f) * delta;
	float result = 0.0f;
	for (int i = 0; i < 16; i++) // Every cell on the way of the ray
	{
		float h = Hash(cell.xz + cell.y * vec2(57.0f, 113.0f));
		if (h < 0.75f)
		{
			vec3 at = cell + 0.5f + 0.34f * vec3(sin(uSeconds * 0.40f + h * 160.0f), sin(uSeconds * 0.31f + h * 290.0f), cos(uSeconds * 0.35f + h * 410.0f)) - origin;
			float dist = dot(at, ray);
			if (dist > 0.4f && dist < wall)
			{
				float d = length(at - ray * dist) / dist; // Angle
				float radius = max(0.0030f, 0.0085f / dist);
				result += smoothstep(radius, radius * 0.3f, d) * smoothstep(0.4f, 1.0f, dist) * (1.0f - smoothstep(5.0f, 9.0f, dist))
					* (0.35f + 0.65f * abs(sin(uSeconds * 0.6f + h * 120.0f)));
			}
		}
		if (min(next.x, min(next.y, next.z)) > wall) break;
		if (next.x < next.y && next.x < next.z) { cell.x += way.x; next.x += delta.x; }
		else if (next.y < next.z) { cell.y += way.y; next.y += delta.y; }
		else { cell.z += way.z; next.z += delta.z; }
	}
	return result;
}

vec3 Smoke(vec3 color, vec3 air, vec2 world, vec4 fire, float seed)
{
	if (fire.z <= 0.0f) return color;
	vec2 d = world - fire.xy;
	if (abs(d.x) > 34.0f || d.y > 12.0f || d.y < -92.0f) return color;
	float height = max(0.0f, -d.y - 6.0f);
	float width = 4.0f + height * 0.17f;
	float sway = sin(uSeconds * 0.9f + height * 0.05f + seed) * height * 0.09f;
	float shape = exp(-pow((d.x - sway) / width, 2.0f)) * smoothstep(0.0f, 14.0f, height) * (1.0f - smoothstep(35.0f, 85.0f, height));
	float puff = Cloudy(vec2((d.x - sway) / 9.0f + seed, d.y / 13.0f + uSeconds * 1.25f));
	color = mix(color, vec3(0.46f, 0.44f, 0.43f) * air, clamp(shape * smoothstep(0.35f, 0.75f, puff) * 0.5f * fire.z, 0.0f, 0.5f));
	for (int i = 0; i < 5; i++)
	{
		float speed = 0.45f + 0.12f * float(i);
		float t = uSeconds * speed + float(i) * 0.37f + seed;
		float life = fract(t);
		float h = Hash(vec2(floor(t), float(i) + seed * 17.0f));
		vec2 at = vec2((h - 0.5f) * 16.0f + sin(life * 9.0f + h * 6.0f) * 4.0f, -4.0f - life * 46.0f);
		float dist = length(d - at);
		color += vec3(1.0f, 0.62f, 0.20f) * smoothstep(1.2f, 0.3f, dist) * (1.0f - life) * fire.z;
	}
	return color;
}

vec3 Rain(vec3 color, vec2 uv, vec2 world)
{
	float amount = uAmounts.x;
	color *= 1.0f - 0.20f * amount;
	color = mix(color, vec3(Luma(color)) * vec3(0.92f, 0.98f, 1.06f), 0.28f * amount);
	float aspect = uSize.x / uSize.y;
	for (int layer = 0; layer < 3; layer++)
	{
		float scale = 26.0f + 16.0f * float(layer);
		vec2 q = Has(FX_3D) ? vec2(ViewAngle(uv.x) / max(0.1f, 2.0f * uLens.z), uv.y - uLens.y) : world / max(1.0f, uWorld.w);
		if (!Has(FX_3D)) q.x *= uWorld.w / max(1.0f, uWorld.z);
		vec2 p = vec2(q.x * aspect + q.y * 0.16f, q.y) * vec2(scale, scale * 0.09f);
		float column = floor(p.x);
		float h = Hash(vec2(column, float(layer)));
		p.y -= uSeconds * (2.6f + 1.2f * h) + h * 17.0f;
		float drop = Hash(vec2(column, floor(p.y) + 40.0f * float(layer)));
		if (drop > 0.55f * amount) continue;
		vec2 f = fract(p);
		float line = smoothstep(0.5f, 0.0f, abs(f.x - 0.5f) * scale / 26.0f * 3.2f) * smoothstep(0.35f, 0.95f, f.y) * step(f.y, 0.97f);
		color += vec3(0.55f, 0.62f, 0.70f) * line * 0.30f * mix(1.0f, 0.5f, uNight);
	}

	if (!Has(FX_3D)) // The drops hit the ground
	{
		vec2 cell = floor(world / 15.0f);
		float h = Hash(cell);
		float t = uSeconds * 1.8f + h * 13.0f;
		float life = fract(t);
		float turn = Hash(cell + floor(t) * 3.0f);
		if (turn < 0.5f * amount)
		{
			vec2 at = (cell + 0.25f + 0.5f * vec2(turn * 2.0f, Hash(cell + floor(t)))) * 15.0f;
			vec2 d = (world - at) * vec2(1.0f, 1.7f);
			color += vec3(0.5f, 0.58f, 0.62f) * smoothstep(0.7f, 0.1f, abs(length(d) - life * 3.6f)) * (1.0f - life) * 0.45f;
		}
	}
	return color;
}

void main()
{
	vec2 uv = iNormCoords;
	int effects = fx();
	if (effects == 0)
	{
		vec4 c = texture(sampler2D(uTexture, uSampler), iNormCoords); //! vec4 c = vec4(1);

		// #71: optional gamma correction at the final composite. uGamma == 1 leaves the image untouched
		// (the default, so the vanilla look is unchanged); other values brighten/darken the midtones.
		if (uGamma != 1.0f)
			c = vec4(pow(max(c.rgb, vec3(0.0f)), vec3(1.0f / uGamma)), c.a);

		oColor = c;
		return;
	}

	if (Has(FX_BRIGHT))
	{
		oColor = vec4(uv.y < uAmounts.w ? BrightParts(uv, abs(vec2(dFdx(uv.x), dFdy(uv.y)))) : vec3(0.0f), 1.0f);
		return;
	}

	if (Has(FX_BLUR_X) || Has(FX_BLUR_Y))
	{
		oColor = vec4(Blur(uv, Has(FX_BLUR_X) ? vec2(uSize.z, 0.0f) : vec2(0.0f, uSize.w)), 1.0f);
		return;
	}

	vec2 world = uWorld.xy + uv * uWorld.zw;
	bool isView = uv.y < uAmounts.w; // Not behind the status bar

	if (Has(FX_HAZE) && isView)
	{
		float near = Has(FX_3D) ? exp(-abs(uv.y - uLens.y) * 9.0f) : 0.5f;
		vec2 p = Has(FX_3D) ? vec2(ViewAngle(uv.x) * 7.0f / max(0.1f, uLens.z), (uv.y - uLens.y) * 60.0f) : world / vec2(22.0f, 9.0f);
		uv.x += (Noise(p + vec2(0.0f, uSeconds * 2.2f)) - 0.5f) * 0.0050f * near;
		uv.y += (Noise(p * 1.3f + vec2(9.0f, uSeconds * 1.8f)) - 0.5f) * 0.0026f * near;
	}

	vec4 source = Src(uv);
	vec3 color = source.rgb;
	bool isShallow = Has(FX_MIRROR) && !Has(FX_3D) && isView && InShallow(uv, 1.0f / uWorld.zw);
	float cover = 1.0f; // How much of a stone is covered by water
	vec3 dry = color;
	vec2 slope = vec2(0.0f);
	float basin = 0.0f, streaks = 0.0f, thin = 0.0f;
	if (isShallow)
	{
		vec4 surface = WaterSurface(world);
		slope = uDepthInfo.z > 0.5f ? 0.26f * ShallowSlope(world) + 1.15f * surface.xy : 0.65f * ShallowSlope(world);
		streaks = CurrentStreaks(world, surface.zw);
		basin = BasinDepth(uv, 1.0f / uWorld.zw);
		if (IsStone(Material(uv)))
		{
			float way = WayToWater(uv, 1.0f / uWorld.zw) + 1.6f * (slope.x + slope.y); // It laps at the stones
			cover = 1.0f - smoothstep(FloodLevel - 2.5f, FloodLevel, way);
			isShallow = cover > 0.0f;
			thin = clamp(way / FloodLevel, 0.0f, 1.0f);
		}
	}
	if (isShallow)
	{
		color = ShallowGround(uv + slope * mix(1.0f, 2.0f, basin) / uWorld.zw, 1.0f / uWorld.zw, mix(0.5f, 1.4f, basin), color);
		color = mix(color, Luma(color) * vec3(0.72f, 1.18f, 1.22f), thin > 0.0f ? 0.80f - 0.45f * thin : 0.0f); // Stones below water lose their warm colour
		basin *= 1.0f - 0.75f * thin; // The light breaks at the surface
	}
	if (isView)
	{
		vec3 air = vec3(1.0f);
		if (Has(FX_LIGHT))
		{
			color = Lit(color, uv, world);
			air = AirLight(world);
		}
		if (isShallow)
		{
			color = ShallowWater(color, uv, world, slope, basin) * (1.0f + 0.36f * streaks);
			if (cover < 1.0f) color = mix(Has(FX_LIGHT) ? Lit(dry, uv, world) : dry, color * 1.12f, cover);
		}
		else if (Has(FX_MIRROR) && !Has(FX_3D) && !Has(FX_OUTSIDE) && !IsFigure(Material(uv))) color = Overflow(color, uv, world);
		if (Has(FX_MIRROR) && IsMirror(Material(uv))) color = Has(FX_3D) ? Mirror3D(color, uv) : Mirror(color, uv);
		if (Has(FX_SMOKE) && !Has(FX_3D))
		{
			color = Smoke(color, air, world, uFire0, 1.3f);
			color = Smoke(color, air, world, uFire1, 2.7f);
			color = Smoke(color, air, world, uFire2, 4.1f);
			color = Smoke(color, air, world, uFire3, 5.9f);
			color = Smoke(color, air, world, uFire4, 7.2f);
			color = Smoke(color, air, world, uFire5, 8.8f);
		}
		if (Has(FX_MIST)) color = Mist(color, air, uv, world);
		if (Has(FX_RAIN) && uAmounts.x > 0.01f) color = Rain(color, uv, world);
		if (Has(FX_DUST))
		{
			if (Has(FX_OUTSIDE) && !Has(FX_3D)) color += FireFlies(world) * smoothstep(0.35f, 0.9f, uNight);
			else if (!Has(FX_OUTSIDE)) color += vec3(0.95f, 0.88f, 0.72f) * (Has(FX_3D) ? Motes3D(uv) : Motes(world)) * air * (0.16f + 0.60f * Luma(color));
		}
		if (Has(FX_BLOOM)) color += Bloom(uv) * 0.55f;
		if (Has(FX_MOOD)) color = Mood(color);
	}

	if (Has(FX_MONITOR))
	{
		// A monitor of 1995: the lines are visible, the edges are a bit darker, the dots glow a little
		vec3 soft = (Src(uv + vec2(uSize.z, 0.0f)).rgb + Src(uv - vec2(uSize.z, 0.0f)).rgb) * 0.5f;
		color = mix(color, max(color, soft), 0.5f);
		float line = 0.5f + 0.5f * cos(uv.y * 240.0f * 6.2831853f);
		color *= mix(1.0f, 0.72f, line * (1.0f - 0.55f * Luma(color)));
		vec2 q = uv * 2.0f - 1.0f;
		color *= 1.08f - 0.20f * dot(q * q, q * q);
	}

	if (uGamma != 1.0f)
		color = pow(max(color, vec3(0.0f)), vec3(1.0f / uGamma));
	oColor = vec4(clamp(color, vec3(0.0f), vec3(1.0f)), 1.0f);
}
