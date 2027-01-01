#include "SpriteSF.h.frag"
#include "CommonResources.glsl"

vec4 Pal(float color)
{
	if ((uFlags & SKF_ZERO_OPAQUE) != 0 && color == 0)
		return vec4(0, 0, 0, 1.0f);

	float palHeight = textureSize(sampler2D(uDayPalette, uPaletteSampler), 0).y; //! float palHeight = 1;
	vec2 uv = PaletteUv(color, uPaletteFrame, palHeight);
	vec4 day = texture(sampler2D(uDayPalette, uPaletteSampler), uv); //! vec4 day = vec4(0);
	vec4 night = texture(sampler2D(uNightPalette, uPaletteSampler), uv); //! vec4 night = vec4(0);
	return mix(day, night, uPaletteBlend);
}

vec4 Raw(vec2 uv)
{
    vec4 color =
		((uFlags & SKF_USE_ARRAY_TEXTURE) != 0)
		? textureLod(sampler2DArray(uSpriteArray, uSpriteSampler), vec3(uv, iLayer), 0.0f) //! ? vec4(1.0f)
		: textureLod(sampler2D(uSprite, uSpriteSampler), uv, 0.0f); //! : vec4(1.0f);
    return ((uFlags & SKF_USE_PALETTE) != 0) ? Pal(color[0]) : color;
}

bool Same(vec4 a, vec4 b) { vec4 d = abs(a - b); return d.r + d.g + d.b < 0.06f && d.a < 0.5f; }

// Rounds the steps of the pixels (option), only for the pictures of the world, not for the windows
vec4 RoundPixels(vec4 color, vec2 uv)
{
    vec2 size = ((uFlags & SKF_USE_ARRAY_TEXTURE) != 0)
        ? vec2(textureSize(sampler2DArray(uSpriteArray, uSpriteSampler), 0).xy) //! ? vec2(1)
        : vec2(textureSize(sampler2D(uSprite, uSpriteSampler), 0)); //! : vec2(1);
    vec2 p = uv * size;
    vec2 perPixel = fwidth(p);
    if (max(perPixel.x, perPixel.y) > 0.8f) return color;
    vec2 f = fract(p) - 0.5f;
    vec2 c = (floor(p) + 0.5f) / size;
    vec2 d = vec2(f.x < 0.0f ? -1.0f : 1.0f, f.y < 0.0f ? -1.0f : 1.0f) / size;
    vec2 low = iUvClamp.xy, high = iUvClamp.zw;
    vec4 h = Raw(c + vec2(d.x, 0.0f)), v = Raw(c + vec2(0.0f, d.y));
    if (Same(h, v) && !Same(h, color) && abs(f.x) + abs(f.y) > 0.5f)
        return h;
    vec4 side = abs(f.x) > abs(f.y) ? h : v;
    vec3 diff = abs(side.rgb - color.rgb);
    float similar = 1.0f - smoothstep(0.08f, 0.36f, diff.r + diff.g + diff.b);
    if (side.a > 0.5f && color.a > 0.5f)
        color.rgb = mix(color.rgb, side.rgb, similar * smoothstep(0.15f, 0.5f, max(abs(f.x), abs(f.y))) * 0.5f);
    return color;
}

vec4 FineColor(vec4 color, vec2 uv, vec2 size)
{
    vec2 at[4];
    vec4 weight;
    XTaps(uv * size, fwidth(uv * size), at, weight);
    vec3 sum = vec3(0.0f);
    float alpha = 0.0f;
    for (int i = 0; i < 4; i++)
    {
        vec2 place = at[i] / size;
        if ((uFlags & SKF_CLAMP_EDGES) != 0) place = clamp(place, iUvClamp.xy, iUvClamp.zw);
        vec4 c = Raw(place);
        sum += c.rgb * c.a * weight[i];
        alpha += c.a * weight[i];
    }
    if (alpha < 0.5f) return vec4(0.0f);
    color = vec4(sum / alpha, 1.0f);

    float scale = size.x / uTexSize.x;
    vec2 perPixel = fwidth(uv * uTexSize);
    if (max(perPixel.x, perPixel.y) < 1.0f)
    {
        vec4 soft[4];
        XSoftTaps(uv * size, scale, at, weight);
        for (int i = 0; i < 4; i++)
        {
            vec2 place = at[i] / size;
            if ((uFlags & SKF_CLAMP_EDGES) != 0) place = clamp(place, iUvClamp.xy, iUvClamp.zw);
            soft[i] = Raw(place);
        }
        color.rgb = XSoftMix(color.rgb, soft, weight, 0.07f);
    }
    return color;
}

void main()
{
    vec2 uv = iTexPosition;

    if ((uFlags & SKF_CLAMP_EDGES) != 0)
		uv = vec2(clamp(uv.x, iUvClamp.x, iUvClamp.z), clamp(uv.y, iUvClamp.y, iUvClamp.w));

    vec4 color = 
		((uFlags & SKF_USE_ARRAY_TEXTURE) != 0)
		? texture(sampler2DArray(uSpriteArray, uSpriteSampler), vec3(uv, iLayer)) //! ? vec4(1.0f)
		: texture(sampler2D(uSprite, uSpriteSampler), uv); //! : vec4(1.0f);

    if ((uFlags & SKF_USE_PALETTE) != 0)
        color = Pal(color[0]);

    vec2 fineSize = ((uFlags & SKF_USE_ARRAY_TEXTURE) != 0)
        ? vec2(textureSize(sampler2DArray(uSpriteArray, uSpriteSampler), 0).xy) //! ? vec2(1)
        : vec2(textureSize(sampler2D(uSprite, uSpriteSampler), 0)); //! : vec2(1);
    bool isFine = fineSize.x > 1.5f * uTexSize.x; // Option, see TextureRefiner.cs
    if (isFine)
        color = FineColor(color, uv, fineSize);
    else if ((uEngineFlags & EF_X_ROUND) != 0 && (uFlags & SKF_NO_TRANSFORM) == 0)
        color = RoundPixels(color, uv);

    if ((iFlags & SF_GRADIENT_PIXELS) != 0)
    {
        vec2 subPixelPos = smoothstep(0, 1, 1 - fract(uv * uTexSize));
        color = color * vec4(vec3(subPixelPos.x * subPixelPos.y + 0.4), 1.0);
    }

#ifdef DEBUG
    // Outline
    if ((uEngineFlags & EF_SHOW_BOUNDING_BOXES) != 0 && (iFlags & SF_NO_BOUNDING_BOX) == 0)
    {
        vec2 factor = step(vec2(0.02), min(iNormCoords, 1.0f - iNormCoords));
        color = mix(color, vec4(1.0f), 1.0f - min(factor.x, factor.y));
    }

    if ((uEngineFlags & EF_SHOW_CAMERA_POSITION) != 0)
    {
		vec2 screenCoords = gl_FragCoord.xy / uResolution;
        float dist = length(vec3(screenCoords, 0) - vec3(0.5, 0.5, 0));
        if (dist < 0.01)
            color = mix(color, vec4(1.0f, 0.0f, 0.0f, 1.0f), 0.4f);
    }

    if ((iFlags & SF_HIGHLIGHT)  != 0) color = color * 1.2;
    if ((iFlags & SF_RED_TINT)   != 0) color = vec4(color.x * 1.5f + 0.3f, color.yz * 0.7f,                       color.w);
    if ((iFlags & SF_GREEN_TINT) != 0) color = vec4(color.x * 0.7f,        color.y * 1.5f + 0.3f, color.z * 0.7f, color.w);
    if ((iFlags & SF_BLUE_TINT)  != 0) color = vec4(color.xy * 0.7f,       color.z * 1.5f + 0.3f,                 color.w);
#endif

    float depth = /*(color.w == 0.0f) ? 1.0f : */ gl_FragCoord.z;
    if (color.w == 0.0f) discard;

    if ((iFlags & SF_DROP_SHADOW) != 0)
        color = vec4(0.0f, 0.0f, 0.0f, 1.0f);

    // Bits 16-21: darkness of the objects in dungeons, 63 = black (see MapObject.cs)
    float darkness = float((iFlags >> 16) & 0x3FU) / 63.0f;
    float tint = float((iFlags >> 22) & 3U) / 3.0f; // Shadow of a cloud outside, warm light in dungeons
    color.rgb *= (iFlags & 0x8000) != 0 ? vec3(1.0f - 0.34f * tint) : mix(vec3(1.0f), vec3(1.22f, 0.97f, 0.70f), tint);
    if ((iFlags & 0x8000) != 0) // Haze in the cities, always this colour of the palette
        color = vec4(mix(color.rgb, Pal(195.0f / 255.0f).rgb, darkness), color.a);
    else
        color = vec4(color.rgb * (1.0f - darkness), color.a);

    if ((iFlags & 0xff000000) != 0) // High order byte = opacity
    {
        float opacity = (((iFlags & 0xff000000) >> 24) / 255.0f);
        color = vec4(color.xyz, color.w * opacity);
    }

#ifdef DEBUG
    if ((uEngineFlags & EF_RENDER_DEPTH) != 0)
		color = DepthToColor(depth);
#endif

    if ((uEngineFlags & EF_X_FIGURES) != 0 && (iFlags & 0x80U) != 0 && color.a > 0.98f)
        color.a = 244.0f / 255.0f; // A figure, see FullscreenQuadSF.frag

    oColor = color;
    gl_FragDepth = ((uEngineFlags & EF_FLIP_DEPTH_RANGE) != 0) ? 1.0f - depth : depth;
}

