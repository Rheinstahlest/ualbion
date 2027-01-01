#include "SkyBoxSF.h.frag"
#include "CommonResources.glsl"

vec4 Pal(float color)
{
	float u = (color * 255.0f/256.f) + (0.5f/256.0f);
    float v = fract((uPaletteFrame + 0.5f) / textureSize(sampler2D(uDayPalette, uPaletteSampler), 0).y); //! float v = 0; 
    vec2 uv = vec2(u, v);

	vec4 day = texture(sampler2D(uDayPalette, uPaletteSampler), uv); //! vec4 day = vec4(0);
	vec4 night = texture(sampler2D(uNightPalette, uPaletteSampler), uv); //! vec4 night = vec4(0);
	return mix(day, night, uPaletteBlend);
}

// The picture with soft transitions instead of big pixels
vec3 SoftSky(vec2 uv)
{
	vec2 size = vec2(textureSize(sampler2D(uTexture, uSampler), 0)); //! vec2 size = vec2(1);
	vec2 p = uv * size - 0.5f;
	vec2 c = floor(p), t = p - c;
	t = t * t * (3.0f - 2.0f * t);
	vec3 result = vec3(0.0f);
	for (int i = 0; i < 4; i++)
	{
		vec2 offset = vec2(float(i & 1), float(i >> 1));
		vec2 at = (c + offset + 0.5f) / size;
		at = vec2(fract(at.x), clamp(at.y, 0.5f / size.y, 1.0f - 0.5f / size.y));
		vec2 w = mix(1.0f - t, t, offset);
		result += Pal(textureLod(sampler2D(uTexture, uSampler), at, 0.0f).r).rgb * w.x * w.y; //! {}
	}
	return result;
}

// The colour of the upper edge of the picture, for the sky above it
vec3 SkyTop()
{
	vec3 result = vec3(0.0f);
	for (int i = 0; i < 6; i++)
		result += SoftSky(vec2((float(i) + 0.5f) / 6.0f, 0.0f));
	return result / 6.0f;
}

// Clouds that drift slowly, stars, sun and moon. uv = position in the picture, height = 0 at its lower edge, 1 at its upper edge
vec3 BetterSky(vec2 uv, float height, float angle, vec3 top)
{
	vec3 color = top;
	if (uv.y >= 0.0f)
	{
		// Two copies take turns, both flow with the wind, and nobody sees them start over
		float high = smoothstep(0.22f, 0.60f, height);
		vec2 wind = vec2(0.030f, 0.0f) * high + vec2(0.0f, 0.010f) * high * (XNoise(vec2(uv.x * 9.0f, height * 6.0f)) - 0.5f);
		float a = fract(uTime * 0.028f), b = fract(uTime * 0.028f + 0.5f);
		vec3 first = SoftSky(uv - wind * (a - 0.5f)), second = SoftSky(uv - wind * (b - 0.5f));
		color = mix(first, second, abs(2.0f * a - 1.0f));
		color = mix(color, top, smoothstep(0.90f, 1.0f, height));
	}

	float night = uPaletteBlend, lum = dot(color, vec3(0.3f, 0.6f, 0.1f));
	float free = smoothstep(0.35f, 0.75f, height);
	vec2 place = vec2(angle * 26.0f, height * 13.0f); // Clouds of another layer, very soft
	float cloud = XNoise(place * 0.55f + vec2(uTime * 0.020f, 0.0f)) * 0.6f + XNoise(place * 1.4f + vec2(uTime * 0.034f, 3.0f)) * 0.28f
		+ XNoise(place * 3.1f + vec2(uTime * 0.05f, 8.0f)) * 0.12f;
	color = mix(color, color * 1.25f + vec3(0.05f, 0.05f, 0.06f) * (1.0f - night), smoothstep(0.40f, 0.95f, cloud) * free * 0.6f);

	if (night > 0.01f)
	{
		vec2 q = vec2(angle * 60.0f, height * 34.0f);
		vec2 cell = floor(q);
		float h = XHash(cell);
		if (h < 0.42f)
		{
			vec2 at = cell + 0.2f + 0.6f * vec2(XHash(cell + 7.0f), XHash(cell + 19.0f));
			float d = length((q - at) * vec2(1.0f, 1.0f));
			float twinkle = 0.65f + 0.35f * sin(uTime * (1.5f + 4.0f * h) + h * 90.0f);
			color += vec3(0.85f, 0.90f, 1.0f) * smoothstep(0.13f, 0.02f, d) * twinkle * night * free * (1.0f - smoothstep(0.25f, 0.6f, lum)) * (0.4f + h);
		}

		vec2 moon = vec2((angle - 1.9f) * 2.2f, height - 1.02f); // Hangs at a fixed place
		float d = length(moon * vec2(1.0f, 0.9f));
		color += vec3(0.80f, 0.86f, 1.0f) * night * (0.85f * smoothstep(0.085f, 0.075f, d) + 0.22f * exp(-d * 7.0f));
	}

	vec2 sun = vec2(atan(sin(angle + 0.95f), cos(angle + 0.95f)) * 1.3f, height - 0.80f);
	float dusk = 4.0f * night * (1.0f - night);
	color += mix(vec3(1.0f, 0.93f, 0.72f), vec3(1.0f, 0.55f, 0.25f), dusk) * exp(-length(sun) * 2.6f) * 0.32f * (1.0f - night);
	return color;
}

void main()
{
	vec2 uv = iTexPosition;
	float outside = -1;
	bool isFreeLook = iNormCoords.x > 1.5f;
	float background = isFreeLook ? iNormCoords.x - 2.0f : iNormCoords.x;
	if (iWorldPosition.z > 0) // The picture is at a fixed place on the horizon, every column has its own angle
	{
		vec2 pos = gl_FragCoord.xy / uResolution;
		uv = vec2(
			iTexPosition.x + iTexPosition.y * atan((pos.x * 2 - 1) * iWorldPosition.z),
			(pos.y - iWorldPosition.x) * iWorldPosition.y);

		if (uv.y < 0 || uv.y >= 1)
			outside = background;
	}

	vec4 color = texture(sampler2D(uTexture, uSampler), uv); //! vec4 color;
	if (outside >= 0)
		color = vec4(outside * 256.0f / 255.0f);

	oColor = Pal(color[0]);
	if (isFreeLook && uv.y < 0.0f) // The original never looks that high
		oColor = vec4(mix(SoftSky(vec2(uv.x, 0.0f)), SkyTop(), clamp(-uv.y * 5.0f, 0.0f, 1.0f)), 1.0f);
	if ((uEngineFlags & EF_X_SKY) != 0 && iWorldPosition.z > 0)
	{
		vec2 pos = gl_FragCoord.xy / uResolution;
		float angle = iTexPosition.x / max(iTexPosition.y, 0.01f) + atan((pos.x * 2 - 1) * iWorldPosition.z);
		if (uv.y < 1.0f)
			oColor = vec4(BetterSky(uv, 1.0f - uv.y, angle, SkyTop()), 1.0f);
	}
	gl_FragDepth = 1.0f;
}

