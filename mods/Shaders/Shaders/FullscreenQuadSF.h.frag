// !!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!
// !!! This file was auto-generated using VeldridGen. It should not be edited by hand. !!!
// !!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!
//!#version 450 // Comments with //! are just for the VS GLSL plugin
//!#extension GL_KHR_vulkan_glsl: enable

layout(set = 0, binding = 0) uniform sampler uSampler; //!
layout(set = 0, binding = 1) uniform texture2D uTexture; //!
layout(set = 0, binding = 2) uniform _Uniform {
    vec4 uRect;
    float uGamma;
    float uEffects;
    float uSeconds;
    float uNight;
    vec4 uSize;
    vec4 uWorld;
    vec4 uLens;
    vec4 uAmounts;
    vec4 uFire0;
    vec4 uFire1;
    vec4 uFire2;
    vec4 uFire3;
    vec4 uFire4;
    vec4 uFire5;
    vec4 uLightArea;
    vec4 uLightInfo;
    vec4 uDepthInfo;
};
layout(set = 0, binding = 3) uniform texture2D uLight; //!
layout(set = 0, binding = 4) uniform texture2D uBloom; //!
layout(set = 0, binding = 5) uniform texture2D uDepth; //!

// UAlbion.Core.Veldrid.FullscreenQuadIntermediate
layout(location = 0) in vec2 iNormCoords;

// UAlbion.Core.Veldrid.SimpleFramebuffer
layout(location = 0) out vec4 oColor;

