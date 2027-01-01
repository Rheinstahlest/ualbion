#include "LightCommon.glsl"
// What the picture of the map gets: the upper half is the light, the lower half says where it comes from.
// Things that stand upright don't get the light of the place that they cover on the map, but of the ground in front of them.
layout(set = 0, binding = 2) uniform texture2D uField;
layout(set = 0, binding = 3) uniform texture2D uFlow;
layout(set = 0, binding = 4) uniform texture2D uReceiver;
layout(set = 0, binding = 5) uniform texture2D uEmission;
layout(location = 0) out vec4 oLight;

// Light (or its direction) for a cell, w = 0: nothing there, 1 = the ground, 2 = something upright
vec4 Get(ivec2 here, bool isFlow)
{
	ivec2 at = here + ivec2(uOrigin.xy), size = textureSize(sampler2D(uReceiver, uS), 0);
	if (at.x < 0 || at.y < 0 || at.x >= size.x || at.y >= size.y) return vec4(0.0f);
	vec4 from = floor(texelFetch(sampler2D(uReceiver, uS), at, 0) * 255.0f + 0.5f);
	if (from.w < 0.5f) return vec4(0.0f);
	vec2 p = vec2(here) + 0.5f - vec2(128.0f);
	vec2 a = (p + from.xy) / uSize.xy, b = (p + from.zy) / uSize.xy;
	float kind = from.x == 128.0f && from.y == 128.0f && from.z == 128.0f ? 1.0f : 2.0f;
	if (isFlow) return vec4(0.5f * (textureLod(sampler2D(uFlow, uS), a, 0.0f).xyz + textureLod(sampler2D(uFlow, uS), b, 0.0f).xyz), kind);
	return vec4(0.5f * from.w / 255.0f * (textureLod(sampler2D(uField, uS), a, 0.0f).rgb + textureLod(sampler2D(uField, uS), b, 0.0f).rgb), kind);
}

void main()
{
	ivec2 window = ivec2(uSize.xy), here = Here();
	bool isFlow = here.y >= window.y;
	if (isFlow) here.y -= window.y;
	vec4 result = Get(here, isFlow);
	if (result.w > 1.5f) // The walls consist of tiles, but nobody should see where one ends and the next one begins
	{
		vec4 sum = vec4(0.0f);
		for (int y = -2; y <= 2; y++)
		for (int x = -2; x <= 2; x++)
		{
			vec4 near = Get(here + ivec2(x, y) * 2, isFlow);
			float w = near.w < 0.5f ? 0.0f : near.w < 1.5f ? 0.35f : 1.0f;
			w *= float((3 - abs(x)) * (3 - abs(y)));
			sum += vec4(near.rgb, 1.0f) * w;
		}
		result.rgb = sum.rgb / max(0.001f, sum.w);
	}

	if (isFlow)
	{
		ivec2 at = here + ivec2(uOrigin.xy), size = textureSize(sampler2D(uEmission, uS), 0);
		bool isMap = at.x >= 0 && at.y >= 0 && at.x < size.x && at.y < size.y;
		oLight = vec4(result.xy, isMap ? texelFetch(sampler2D(uEmission, uS), at, 0).a : 0.0f, 1.0f);
	}
	else
		oLight = vec4(result.rgb, 1.0f);
}
