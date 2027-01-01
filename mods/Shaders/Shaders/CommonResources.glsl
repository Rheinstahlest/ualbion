//!#version 450
//#extension GL_KHR_vulkan_glsl: enable

#define DEPTH_COLOR(depth) (vec4(       \
    (int((depth) * 1024) % 10) / 10.0f, \
	20 * (max((depth), 0.95) -0.95),    \
	20 *  min((depth), 0.05), 1.0f))

// Optional effects, all off by default (see PostEffectManager.cs). They are the upper bits of uEngineFlags.
#define EF_X_DETAIL     0x10000U
#define EF_X_ROUND      0x20000U
#define EF_X_SKY        0x40000U
#define EF_X_MIRROR     0x80000U
#define EF_X_PARALLAX   0x100000U
#define EF_X_MATERIAL   0x200000U
#define EF_X_FLICKER    0x400000U
#define EF_X_WIND       0x800000U
#define EF_X_FIGURES    0x1000000U
#define EF_X_FINE       0x2000000U // The textures have more pixels than the original
#define XScale(flags) (1.0f + float(((flags) >> 26) & 3U))

float XHash(vec2 cell)
{
	uvec2 p = uvec2(ivec2(cell)) * uvec2(1597334677U, 3812015801U);
	uint n = (p.x ^ p.y) * 1597334677U;
	n ^= n >> 15;
	return float((n * 2246822519U) >> 8) / 16777215.0f;
}

float XNoise(vec2 p)
{
	vec2 cell = floor(p);
	vec2 t = p - cell;
	t = t * t * (3.0f - 2.0f * t);
	return mix(
		mix(XHash(cell), XHash(cell + vec2(1, 0)), t.x),
		mix(XHash(cell + vec2(0, 1)), XHash(cell + vec2(1, 1)), t.x), t.y);
}

// Breaks up the big pixels and the repetition of the textures: fine grain that is smaller than a pixel of the graphics,
// and large soft spots that go over several tiles. position in tiles, texels per tile, fade = 0 in the distance
vec3 XDetail(vec3 color, vec2 position, float texels, float fade)
{
	float lum = dot(color, vec3(0.299f, 0.587f, 0.114f));
	float grain = XNoise(position * texels * 2.0f) * 0.6f + XNoise(position * texels * 5.0f + 7.0f) * 0.4f - 0.5f;
	float scratch = XNoise(vec2(position.x * texels * 0.7f, position.y * texels * 4.0f) + 31.0f) - 0.5f;
	float spots = XNoise(position * 0.43f + 3.0f) * 0.65f + XNoise(position * 1.3f + 11.0f) * 0.35f - 0.5f;
	float amount = (0.34f * grain + 0.12f * scratch) * fade * (1.0f - 0.5f * lum) + 0.26f * spots;
	return color * (1.0f + amount) + vec3(0.02f, 0.0f, -0.02f) * spots * lum;
}

// Fine textures: where to look for the colours of a pixel on the screen, and how much they count. p = position in texels.
// Enlarged: the four texels around it, with a slightly sharper transition. Made smaller: four places inside the pixel.
void XTaps(vec2 p, vec2 perPixel, out vec2 at[4], out vec4 weight)
{
	float size = max(perPixel.x, perPixel.y);
	if (size < 1.0f)
	{
		vec2 c = floor(p - 0.5f) + 0.5f, t = p - c;
		t = mix(t, smoothstep(vec2(0.0f), vec2(1.0f), t), 0.6f);
		at[0] = c; at[1] = c + vec2(1.0f, 0.0f); at[2] = c + vec2(0.0f, 1.0f); at[3] = c + vec2(1.0f, 1.0f);
		weight = vec4((1.0f - t.x) * (1.0f - t.y), t.x * (1.0f - t.y), (1.0f - t.x) * t.y, t.x * t.y);
	}
	else
	{
		vec2 r = perPixel * 0.25f;
		at[0] = p + r * vec2(-1.0f, -1.0f); at[1] = p + r * vec2(1.0f, -1.0f); at[2] = p + r * vec2(-1.0f, 1.0f); at[3] = p + r * vec2(1.0f, 1.0f);
		weight = vec4(0.25f);
	}
}

// The four pixels of the original around a place, p = position in fine texels
void XSoftTaps(vec2 p, float scale, out vec2 at[4], out vec4 weight)
{
	vec2 q = p / scale;
	vec2 c = floor(q - 0.5f) + 0.5f, t = q - c;
	t = t * t * (3.0f - 2.0f * t);
	for (int i = 0; i < 4; i++)
		at[i] = (c + vec2(float(i & 1), float(i >> 1))) * scale + 0.25f;
	weight = vec4((1.0f - t.x) * (1.0f - t.y), t.x * (1.0f - t.y), (1.0f - t.x) * t.y, t.x * t.y);
}

// Little contrast between them: a surface, e.g. stone, there the transitions are soft. Much contrast: an outline.
// edge = the contrast from which on it begins to be an outline. Small for figures, their faces only consist of a few pixels.
vec3 XSoftMix(vec3 cut, vec4 soft[4], vec4 weight, float edge)
{
	vec3 sum = vec3(0.0f);
	float low = 9.0f, high = -9.0f;
	vec2 lowTone = vec2(9.0f), highTone = vec2(-9.0f); // Stripes can have the same brightness and still be stripes
	for (int i = 0; i < 4; i++)
	{
		if (soft[i].a < 0.5f) return cut; // The edge of the picture
		float l = dot(soft[i].rgb, vec3(0.3f, 0.59f, 0.11f));
		low = min(low, l);
		high = max(high, l);
		vec2 tone = vec2(soft[i].r - soft[i].g, soft[i].g - soft[i].b);
		lowTone = min(lowTone, tone);
		highTone = max(highTone, tone);
		sum += soft[i].rgb * weight[i];
	}
	vec2 tones = highTone - lowTone;
	float contrast = max(high - low, 0.7f * max(tones.x, tones.y));
	return mix(sum, cut, 0.92f * smoothstep(edge, edge * 2.25f, contrast));
}

uint Oscillate(uint x, uint frameCount)
{
	if (frameCount < 2) return 0;
	const uint period = 2 * (frameCount - 1);
	const uint y = x % period;
	return (y >= frameCount) ? period - y : y;
}

uint Cycle(uint x, uint frameCount)
{
	return x % frameCount;
}

vec4 NumToColor(uint num)
{
	const uint nibble1 = (num & 0xff0000) >> 16;
	const uint nibble2 = (num & 0xff00) >> 8;
	const uint nibble3 = num & 0xff;
	return vec4(nibble1 / 255.0f, nibble2 / 255.0f, nibble3 / 255.0f, 1.0f);
}

vec4 DepthToColor(float depth)
{
	return NumToColor(512 * uint((1.0f - depth) * 4095));
}

vec2 PaletteUv(float color, uint paletteFrame, float paletteHeight)
{
	const float u = (color * 255.0f/256.f) + (0.5f/256.0f);
    const float v = 1.0f - fract((paletteFrame + 0.5f) / paletteHeight); //! float v = 0; 
    return vec2(u, v);
}

float FilledRect(vec2 pos, float left, float top, float right, float bottom)
{
	vec4 dims = vec4(left, top, right, bottom);
	float t;
	t = step(dims.y, pos.y) - step(dims.w, pos.y);
	t *= step(dims.x, pos.x) - step(dims.z, pos.x);
	return t;
}

float EmptyRect(vec2 pos, float left, float top, float right, float bottom, float thickness)
{
	vec4 dims = vec4(left, top, right, bottom);
	vec4 innerDims = dims + vec4(thickness, thickness, -thickness, -thickness);
	float outer =
		(step(dims.x, pos.x) - step(dims.z, pos.x))
		*
		(step(dims.y, pos.y) - step(dims.w, pos.y))
		;

	float inner = 1.0 -
		(step(innerDims.x, pos.x) - step(innerDims.z, pos.x))
		*
		(step(innerDims.y, pos.y) - step(innerDims.w, pos.y))
		;

	return outer * inner;
}

bool flag(uint x, uint y) { return (x & y) != 0; }

