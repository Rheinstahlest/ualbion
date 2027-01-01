#include "LightCommon.glsl"
// The scene with half the size, for the rays that go far
layout(set = 0, binding = 2) uniform texture2D uEmit;
layout(set = 0, binding = 3) uniform texture2D uSigma;
layout(location = 0) out vec4 oEmit;
layout(location = 1) out vec4 oSigma;

void main()
{
	ivec2 at = Here() * 2;
	vec4 e = vec4(0.0f), s = vec4(0.0f);
	for (int i = 0; i < 4; i++)
	{
		ivec2 p = at + ivec2(i & 1, i >> 1);
		e += texelFetch(sampler2D(uEmit, uS), p, 0);
		s += texelFetch(sampler2D(uSigma, uS), p, 0);
	}
	oEmit = e * 0.25f;
	oSigma = s * 0.25f;
}
