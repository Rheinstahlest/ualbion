#include "LightCommon.glsl"
// What gives off light (oEmit, per cell) and what holds it back (oSigma, for red, green and blue, per cell)
layout(set = 0, binding = 2) uniform texture2D uMaterial;
layout(set = 0, binding = 3) uniform texture2D uEmission;
layout(set = 0, binding = 4) uniform texture2D uLast;
layout(set = 0, binding = 5) uniform texture2D uAlbedo;
layout(location = 0) out vec4 oEmit;
layout(location = 1) out vec4 oSigma;

vec3 SigmaAt(ivec2 at)
{
	ivec2 size = textureSize(sampler2D(uMaterial, uS), 0);
	if (at.x < 0 || at.y < 0 || at.x >= size.x || at.y >= size.y) return vec3(1.0f);
	vec3 s = texelFetch(sampler2D(uMaterial, uS), at, 0).rgb;
	return s * s;
}

// The light of the last frame. The window may have moved since then, so the place on the map counts.
vec3 LastAt(ivec2 at)
{
	ivec2 p = at - ivec2(uOrigin.zw);
	ivec2 size = ivec2(uSize.xy);
	if (uInfo.x < 0.5f || p.x < 0 || p.y < 0 || p.x >= size.x || p.y >= size.y) return vec3(0.0f);
	float edge = float(min(min(p.x, p.y), min(size.x - 1 - p.x, size.y - 1 - p.y)));
	return texelFetch(sampler2D(uLast, uS), p, 0).rgb * clamp(edge / 8.0f, 0.0f, 1.0f); // Nothing flashes up at the edge
}

void main()
{
	ivec2 at = Here() + ivec2(uOrigin.xy);
	vec3 sigma = SigmaAt(at);
	ivec2 size = textureSize(sampler2D(uMaterial, uS), 0);
	vec3 emit = vec3(0.0f);
	bool isMap = at.x >= 0 && at.y >= 0 && at.x < size.x && at.y < size.y;
	if (isMap)
	{
		emit = texelFetch(sampler2D(uEmission, uS), at, 0).rgb;
		emit *= emit;
	}

	float density = max(sigma.r, max(sigma.g, sigma.b));
	if (density > 0.02f && isMap) // Throws back what arrives at its surface, in its own colour
	{
		vec3 sum = vec3(0.0f);
		float open = 0.0f;
		for (int i = 0; i < 4; i++)
		{
			ivec2 near = at + (i == 0 ? ivec2(2, 0) : i == 1 ? ivec2(-2, 0) : i == 2 ? ivec2(0, 2) : ivec2(0, -2));
			vec3 s = SigmaAt(near);
			float part = 1.0f - clamp(max(s.r, max(s.g, s.b)) * 2.0f, 0.0f, 1.0f);
			sum += part * LastAt(near);
			open += part;
		}
		emit += uInfo.y * texelFetch(sampler2D(uAlbedo, uS), at, 0).rgb * sigma * sum / max(1.0f, open);
	}

	vec2 p = vec2(Here()) + 0.5f;
	for (int i = 0; i < int(uInfo.w); i++) // Only the feet
	{
		vec2 d = (p - uBody[i].xy) * vec2(1.0f, 1.4f);
		sigma += uBody[i].w * smoothstep(uBody[i].z + 0.5f, uBody[i].z - 0.5f, length(d));
	}

	oEmit = vec4(emit, 1.0f);
	oSigma = vec4(sigma, 1.0f);
}
