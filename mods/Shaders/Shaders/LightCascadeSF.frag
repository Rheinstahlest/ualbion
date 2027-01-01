#include "LightCommon.glsl"
// Radiance cascades (Alexander Sannikov): every level looks four times as far as the one below it, with four times as many
// directions but only a quarter of the probes. The picture consists of blocks, one for every direction, with all probes in it.
layout(set = 0, binding = 2) uniform texture2D uEmit;
layout(set = 0, binding = 3) uniform texture2D uSigma;
layout(set = 0, binding = 4) uniform texture2D uUpper;
layout(location = 0) out vec4 oLight;

const float PI2 = 6.2831853f;

// Beer-Lambert: every cell lets a part of every colour through
vec3 Trace(vec2 from, vec2 to, float cell, inout vec3 open)
{
	vec2 way = (to - from) / cell;
	float distance = length(way);
	int steps = max(1, int(ceil(distance)));
	way /= float(steps);
	float part = distance / float(steps) * cell;
	vec2 p = from / cell + way * 0.5f;
	ivec2 size = ivec2(uSize.xy / cell);
	vec3 sum = vec3(0.0f);
	for (int i = 0; i < steps; i++, p += way)
	{
		ivec2 at = ivec2(floor(p));
		if (at.x < 0 || at.y < 0 || at.x >= size.x || at.y >= size.y) { open = vec3(0.0f); break; }
		vec3 sigma = texelFetch(sampler2D(uSigma, uS), at, 0).rgb * part;
		vec3 through = exp(-sigma);
		sum += open * texelFetch(sampler2D(uEmit, uS), at, 0).rgb * part * (1.0f - through) / max(sigma, vec3(0.0001f));
		open *= through;
		if (max(open.r, max(open.g, open.b)) < 0.01f) { open = vec3(0.0f); break; }
	}
	return sum;
}

// The light that arrives at a probe of the level above from the four directions that belong to this one
vec3 Upper(ivec2 probe, int direction, ivec2 probes, int blocks)
{
	vec3 sum = vec3(0.0f);
	for (int i = 0; i < 4; i++)
	{
		int d = direction * 4 + i;
		sum += texelFetch(sampler2D(uUpper, uS), ivec2(d % blocks, d / blocks) * probes + probe, 0).rgb;
	}
	return sum * 0.25f;
}

void main()
{
	int level = int(uSize.z);
	float cell = float(1 << level);
	ivec2 probes = ivec2(uSize.xy) >> level;
	int blocks = 2 << level;
	ivec2 block = Here() / probes, probe = Here() - block * probes;
	int direction = block.y * blocks + block.x;
	float angle = (float(direction) + 0.5f) / float(blocks * blocks) * PI2;
	vec2 look = vec2(cos(angle), sin(angle));
	float start = (float(1 << (2 * level)) - 1.0f) / 3.0f, end = (float(1 << (2 * level + 2)) - 1.0f) / 3.0f;
	vec2 here = (vec2(probe) + 0.5f) * cell;

	bool isTop = uSize.w > 0.5f;
	vec2 q = (vec2(probe) + 0.5f) * 0.5f - 0.5f;
	ivec2 next = ivec2(floor(q)), nextProbes = probes / 2;
	vec2 t = q - vec2(next);
	vec3 result = vec3(0.0f);
	if (isTop || level > 1)
	{
		vec3 open = vec3(1.0f);
		result = Trace(here + look * start, here + look * end, cell, open);
		if (!isTop && max(open.r, max(open.g, open.b)) > 0.0f)
		{
			vec3 far = vec3(0.0f);
			for (int i = 0; i < 4; i++)
			{
				ivec2 o = ivec2(i & 1, i >> 1);
				float w = (o.x == 1 ? t.x : 1.0f - t.x) * (o.y == 1 ? t.y : 1.0f - t.y);
				far += w * Upper(clamp(next + o, ivec2(0), nextProbes - 1), direction, nextProbes, blocks * 2);
			}
			result += open * far;
		}
	}
	else
	{
		// The rays end exactly where those of the next probes begin, otherwise light would leak around thin walls
		for (int i = 0; i < 4; i++)
		{
			ivec2 o = ivec2(i & 1, i >> 1), nextProbe = clamp(next + o, ivec2(0), nextProbes - 1);
			float w = (o.x == 1 ? t.x : 1.0f - t.x) * (o.y == 1 ? t.y : 1.0f - t.y);
			vec3 open = vec3(1.0f);
			vec3 light = Trace(here + look * start, (vec2(nextProbe) + 0.5f) * cell * 2.0f + look * end, cell, open);
			if (max(open.r, max(open.g, open.b)) > 0.0f)
				light += open * Upper(nextProbe, direction, nextProbes, blocks * 2);
			result += w * light;
		}
	}
	oLight = vec4(result, 1.0f);
}
