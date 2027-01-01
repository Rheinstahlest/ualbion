#include "LightCommon.glsl"
// Everything together: the light of the fires and lamps with their shadows, and the soft light of the cascades
layout(set = 0, binding = 2) uniform texture2D uSigma;
layout(set = 0, binding = 3) uniform texture2D uCascade;
layout(location = 0) out vec4 oField;
layout(location = 1) out vec4 oFlow; // Where it comes from

vec3 Through(vec2 from, vec2 to, float distance)
{
	int steps = max(1, int(ceil(distance))); // At least one look per cell, so that nothing gets through thin things
	vec2 way = (to - from) / float(steps), p = from + way * 0.5f;
	float part = distance / float(steps);
	vec3 sum = vec3(0.0f);
	for (int i = 0; i < steps; i++, p += way)
	{
		sum += textureLod(sampler2D(uSigma, uS), p / uSize.xy, 0.0f).rgb;
		if (min(sum.r, min(sum.g, sum.b)) * part > 5.0f) return vec3(0.0f);
	}
	return exp(-sum * part);
}

void main()
{
	vec2 here = vec2(Here()) + 0.5f;
	vec3 sum = vec3(0.0f);
	vec2 flow = vec2(0.0f);
	ivec2 probes = ivec2(uSize.xy);
	for (int i = 0; i < 4; i++)
	{
		vec3 light = 0.25f * texelFetch(sampler2D(uCascade, uS), ivec2(i & 1, i >> 1) * probes + Here(), 0).rgb;
		float angle = (float(i) + 0.5f) * 1.5707963f;
		sum += light;
		flow += (light.r + light.g + light.b) * vec2(cos(angle), sin(angle));
	}

	for (int i = 0; i < int(uInfo.z); i++)
	{
		vec2 way = uLightAt[i].xy - here;
		float distance = length(way), amount = 1.0f - distance / uLightAt[i].z;
		if (amount <= 0.0f) continue;
		vec3 light = uLightColour[i].rgb * amount * amount;
		light *= Through(here, uLightAt[i].xy, distance);
		sum += light;
		flow += (light.r + light.g + light.b) * way / max(distance, 4.0f);
	}

	oField = vec4(sum, 1.0f);
	oFlow = vec4(flow / max(0.0001f, sum.r + sum.g + sum.b), 0.0f, 1.0f);
}
