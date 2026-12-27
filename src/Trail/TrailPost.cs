using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor.Trail;

/// <summary>
/// The look of the side-on game on top of the lit scene: the scene is drawn off screen, what is bright in it glows
/// into what is around it (a bright pass at a quarter of the size, blurred both ways and added back), the picture is
/// graded (the chapter's saturation, a soft shoulder so lamps do not clip to flat white), and every lamp lights the
/// air round it - a soft disc of its colour, facing the camera, added in the scene where the lamp is, so a wall in
/// front of the lamp hides it and the mist thickens it.
///
/// Costs one full-size pass and three quarter-size ones. Off at the Low preset and with VIEWWOR_POST=0 (the scene
/// is then drawn straight to the screen, as before).
/// </summary>
public sealed unsafe class TrailPost : IDisposable
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("VIEWWOR_POST") != "0";
    RenderTexture2D scene, a, b; int w, h; bool has, ok = true;
    Shader bright, blur, final; int blurDir, finGlow, finSat, finTex1, finAmount;
    Texture2D halo;
    public bool On => Enabled && ok && Settings.Quality != Settings.Preset.Low && bright.Id != 0 && blur.Id != 0 && final.Id != 0;

    const string Vs = @"#version 330
in vec3 vertexPosition; in vec2 vertexTexCoord; in vec4 vertexColor;
uniform mat4 mvp; out vec2 uv; out vec4 tint;
void main() { uv = vertexTexCoord; tint = vertexColor; gl_Position = mvp * vec4(vertexPosition, 1.0); }";
    const string BrightFs = @"#version 330
in vec2 uv; in vec4 tint; uniform sampler2D texture0; out vec4 o;
void main()
{   // what is brighter than a lit wall: lamps, lit windows, lanterns, fire - and a little of everything near them
    vec3 c = texture(texture0, uv).rgb;
    float l = max(c.r, max(c.g, c.b));
    o = vec4(c * smoothstep(0.40, 0.85, l), 1.0);
}";
    const string BlurFs = @"#version 330
in vec2 uv; in vec4 tint; uniform sampler2D texture0; uniform vec2 dir; out vec4 o;
void main()
{
    vec3 c = texture(texture0, uv).rgb * 0.2270;
    c += (texture(texture0, uv + dir * 1.3846).rgb + texture(texture0, uv - dir * 1.3846).rgb) * 0.3162;
    c += (texture(texture0, uv + dir * 3.2308).rgb + texture(texture0, uv - dir * 3.2308).rgb) * 0.0703;
    o = vec4(c, 1.0);
}";
    const string FinalFs = @"#version 330
in vec2 uv; in vec4 tint; uniform sampler2D texture0; uniform sampler2D glowTex; uniform float amount; uniform float saturation; out vec4 o;
void main()
{
    vec3 c = texture(texture0, uv).rgb + texture(glowTex, uv).rgb * amount;
    float l = dot(c, vec3(0.299, 0.587, 0.114));
    c = mix(vec3(l), c, saturation);
    float m = max(c.r, max(c.g, c.b));                 // a soft shoulder above 0.8, on the brightest channel (the hue is kept)
    if (m > 0.8) c *= (0.8 + (m - 0.8) / (1.0 + (m - 0.8) * 1.6)) / m;
    o = vec4(c, 1.0);
}";

    public TrailPost()
    {
        if (!Enabled) return;
        bright = LoadShaderFromMemory(Gfx.FixGlsl(Vs), Gfx.FixGlsl(BrightFs));
        blur = LoadShaderFromMemory(Gfx.FixGlsl(Vs), Gfx.FixGlsl(BlurFs));
        final = LoadShaderFromMemory(Gfx.FixGlsl(Vs), Gfx.FixGlsl(FinalFs));
        blurDir = GetShaderLocation(blur, "dir");
        finGlow = GetShaderLocation(final, "glowTex"); finSat = GetShaderLocation(final, "saturation"); finAmount = GetShaderLocation(final, "amount");
        var img = GenImageGradientRadial(96, 96, 0f, Color.White, Color.Black);
        halo = LoadTextureFromImage(img); UnloadImage(img);
        SetTextureFilter(halo, TextureFilter.Bilinear);
    }

    /// <summary>A colour target (with a depth texture when the scene is drawn into it). Built by hand like the shadow
    /// map's: raylib's own render texture attaches a depth renderbuffer, which comes back incomplete on some drivers
    /// (Mesa's software renderer among them).</summary>
    static RenderTexture2D Target(int W, int H, bool depth)
    {
        var t = new RenderTexture2D { Id = Rlgl.LoadFramebuffer() };
        if (t.Id == 0) return t;
        Rlgl.EnableFramebuffer(t.Id);
        t.Texture.Id = Rlgl.LoadTexture(null, W, H, PixelFormat.UncompressedR8G8B8A8, 1);
        t.Texture.Width = W; t.Texture.Height = H; t.Texture.Mipmaps = 1; t.Texture.Format = PixelFormat.UncompressedR8G8B8A8;
        Rlgl.FramebufferAttach(t.Id, t.Texture.Id, 0, 100, 0);
        if (depth)
        {
            t.Depth.Id = Rlgl.LoadTextureDepth(W, H, false);
            t.Depth.Width = W; t.Depth.Height = H; t.Depth.Mipmaps = 1; t.Depth.Format = (PixelFormat)19;
            Rlgl.FramebufferAttach(t.Id, t.Depth.Id, 100, 100, 0);
        }
        bool complete = Rlgl.FramebufferComplete(t.Id);
        Rlgl.DisableFramebuffer();
        if (!complete) { Drop(ref t); return t; }
        SetTextureFilter(t.Texture, TextureFilter.Bilinear); SetTextureWrap(t.Texture, TextureWrap.Clamp);
        return t;
    }
    static void Drop(ref RenderTexture2D t)
    {
        if (t.Id != 0) Rlgl.UnloadFramebuffer(t.Id);
        if (t.Texture.Id != 0) Rlgl.UnloadTexture(t.Texture.Id);
        if (t.Depth.Id != 0) Rlgl.UnloadTexture(t.Depth.Id);
        t = default;
    }
    void Free() { if (!has) return; Drop(ref scene); Drop(ref a); Drop(ref b); has = false; }

    void Size()
    {
        int W = Math.Max(16, (int)(GetScreenWidth() * Settings.RenderScale * Settings.Dyn)), H = Math.Max(16, (int)(GetScreenHeight() * Settings.RenderScale * Settings.Dyn));
        if (has && W == w && H == h) return;
        Free();
        scene = Target(W, H, true); a = Target(Math.Max(8, W / 4), Math.Max(8, H / 4), false); b = Target(Math.Max(8, W / 4), Math.Max(8, H / 4), false);
        ok = scene.Id != 0 && a.Id != 0 && b.Id != 0;
        w = W; h = H; has = true;
    }

    /// <summary>The scene is drawn between Begin and End.</summary>
    public bool Begin() { Size(); if (!ok) return false; BeginTextureMode(scene); return true; }

    /// <summary>The air round the lamps: call inside the 3D pass, after everything solid.</summary>
    public void Haloes(Camera3D cam, IEnumerable<PLight> lights, float mist)
    {
        if (halo.Id == 0) return;
        Rlgl.DrawRenderBatchActive();
        Rlgl.DisableDepthMask();
        BeginBlendMode(BlendMode.Additive);
        foreach (var l in lights)
        {
            float k = Math.Clamp(l.Intensity / 3f, 0.25f, 1.6f) * (0.14f + mist * 3f);
            var c = new Color((int)Math.Clamp(l.Col.R * k, 0, 255), (int)Math.Clamp(l.Col.G * k, 0, 255), (int)Math.Clamp(l.Col.B * k, 0, 255), 255);
            DrawBillboard(cam, halo, l.Pos, MathF.Min(l.Radius, 9f) * 0.62f, c);          // the wide, faint air
            var c2 = new Color(c.R / 2 + 30, c.G / 2 + 24, c.B / 2 + 16, 255);
            DrawBillboard(cam, halo, l.Pos, 0.85f, c2);                                 // the flame itself
        }
        Rlgl.DrawRenderBatchActive();
        EndBlendMode();
        Rlgl.EnableDepthMask();
    }

    /// <summary>Ends the off-screen pass and puts the finished picture on the screen (inside BeginDrawing).</summary>
    public void End(float saturation, float glow)
    {
        EndTextureMode();
        var src = new Rectangle(0, 0, w, -h);
        var q = new Rectangle(0, 0, a.Texture.Width, a.Texture.Height); var qs = new Rectangle(0, 0, a.Texture.Width, -a.Texture.Height);
        BeginTextureMode(a); BeginShaderMode(bright); DrawTexturePro(scene.Texture, src, q, Vector2.Zero, 0, Color.White); EndShaderMode(); EndTextureMode();
        for (int pass = 0; pass < 2; pass++)
        {
            BeginTextureMode(b); BeginShaderMode(blur); SetShaderValue(blur, blurDir, new Vector2((1f + pass) / a.Texture.Width, 0), ShaderUniformDataType.Vec2);
            DrawTexturePro(a.Texture, qs, q, Vector2.Zero, 0, Color.White); EndShaderMode(); EndTextureMode();
            BeginTextureMode(a); BeginShaderMode(blur); SetShaderValue(blur, blurDir, new Vector2(0, (1f + pass) / a.Texture.Height), ShaderUniformDataType.Vec2);
            DrawTexturePro(b.Texture, qs, q, Vector2.Zero, 0, Color.White); EndShaderMode(); EndTextureMode();
        }
        BeginShaderMode(final);
        SetShaderValue(final, finSat, saturation, ShaderUniformDataType.Float);
        SetShaderValue(final, finAmount, glow, ShaderUniformDataType.Float);
        SetShaderValueTexture(final, finGlow, a.Texture);
        DrawTexturePro(scene.Texture, src, new Rectangle(0, 0, GetScreenWidth(), GetScreenHeight()), Vector2.Zero, 0, Color.White);
        EndShaderMode();
    }

    public void Dispose()
    {
        Free();
        if (halo.Id != 0) UnloadTexture(halo);
        if (bright.Id != 0) UnloadShader(bright); if (blur.Id != 0) UnloadShader(blur); if (final.Id != 0) UnloadShader(final);
    }
}
