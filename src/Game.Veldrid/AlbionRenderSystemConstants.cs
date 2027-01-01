// ReSharper disable InconsistentNaming
namespace UAlbion.Game.Veldrid;

public static class AlbionRenderSystemConstants
{
    // Misc components
    public const string C_GameWindow   = "c_gamewindow";
    public const string C_ImGui        = "c_imgui";
    public const string C_InputRouter  = "c_inputrouter";
    public const string C_WindowUpdater= "c_windowupdater";

    // Framebuffers
    public const string FB_Game        = "fb_game";
    public const string FB_Screen      = "fb_screen";
    /// <summary>Offscreen mirror for the main game render — readable from CPU for
    /// /screenshot. Sys_Default renders into FB_Render then composites it to FB_Screen
    /// (the swapchain) via the P_Composite pass.</summary>
    public const string FB_Render      = "fb_render";

    // Render passes
    public const string FB_World       = "fb_world"; // The world without the windows, only if there are effects
    public const string FB_Glow1       = "fb_glow1"; // The glow of bright things, a quarter of the width and height
    public const string FB_Glow2       = "fb_glow2";
    public const string P_World        = "p_world";
    public const string P_GlowBright   = "p_glow_bright"; // FB_World -> FB_Glow1
    public const string P_GlowBlurX    = "p_glow_blur_x"; // FB_Glow1 -> FB_Glow2
    public const string P_GlowBlurY    = "p_glow_blur_y"; // FB_Glow2 -> FB_Glow1
    public const string S_GlowBright   = "s_glow_bright";
    public const string S_GlowBlurX    = "s_glow_blur_x";
    public const string S_GlowBlurY    = "s_glow_blur_y";
    public const string P_Effects      = "p_effects"; // FB_World -> FB_Render
    public const string S_Effects      = "s_effects";
    public const string P_Composite    = "p_composite"; // FB_Render -> FB_Screen
    public const string P_Debug        = "p_debug";
    public const string P_Game         = "p_game";

    // Renderers
    public const string R_Blended      = "r_blended";
    public const string R_Debug        = "r_debug";
    public const string R_Etm          = "r_etm";
    public const string R_Mesh         = "r_mesh";
    public const string R_Quad         = "r_quad"; // FullscreenQuadRenderer
    public const string R_Sky          = "r_sky";
    public const string R_Sprite       = "r_sprite";
    public const string R_Tile         = "r_tile";

    // Renderable Sources
    public const string S_Blended      = "s_blended";
    public const string S_Composite    = "s_composite"; // emits a single FullscreenQuad over FB_Render
    public const string S_Debug        = "s_debug";
    public const string S_Etm          = "s_etm";
    public const string S_Mesh         = "s_mesh";
    public const string S_Sky          = "s_sky";
    public const string S_Sprite       = "s_sprite";
    public const string S_Tile         = "s_tile";

    // Systems
    public const string Sys_Default    = "sys_default";
    public const string Sys_Debug      = "sys_debug";
}