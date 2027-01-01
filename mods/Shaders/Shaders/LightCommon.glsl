// The new light for the flat maps. See LightFieldRenderer.cs for the order of the passes.
// All positions are in cells of the light, 8 per tile, counted from the upper left corner of the visible part (the window).
layout(set = 0, binding = 0) uniform sampler uS;
layout(set = 0, binding = 1) uniform _Uniform
{
	vec4 uSize;    // Width and height of the window, level, 1 = highest level
	vec4 uOrigin;  // Window on the map now (xy) and in the last frame (zw)
	vec4 uInfo;    // 1 = the last frame is usable, how much light is thrown back, number of lights, number of people
	vec4 uLightAt[64];     // Position, radius, not used
	vec4 uLightColour[64];
	vec4 uBody[32];        // Position, radius, density
};

ivec2 Here() { return ivec2(gl_FragCoord.xy); }
