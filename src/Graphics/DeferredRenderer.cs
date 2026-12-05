using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;

namespace ZeEngine.Graphics;

/// <summary>
/// The passes behind <see cref="LightingSystem"/>: a color buffer and a normal buffer filled by the scene,
/// a light buffer filled by the lights (with shadows from the stencil buffer), and a composite that
/// multiplies the colors by the light.
///
/// Lights and casters live in world space. Everything is converted to screen pixels with the view matrix
/// before drawing, so the shaders never need to know about the camera.
/// </summary>
public class DeferredRenderer : IDisposable
{
    private struct ShadowEdge
    {
        public Vector2 A;
        public Vector2 B;
        public Color Packed;
    }

    // Stencil values: the buffer is cleared to 1. Shadow hulls raise it to 2 (not lit). Areas that must
    // never be shadowed are written as 0 by the prepareStencil callback, which stops hulls from raising them.
    private readonly DepthStencilState _stencilWrite;
    private readonly DepthStencilState _stencilTest;
    private readonly BlendState _shadowBlendState;
    private readonly DepthStencilState _stencilShadowExclude;

    private readonly List<ShadowEdge> _edges = new();
    private readonly List<int> _visibleEdges = new();
    private readonly List<Vector2> _transformed = new();

    private RenderTargetBinding[] _previousTargets = Array.Empty<RenderTargetBinding>();
    private bool _disposed;

    /// <summary>The unlit sprite drawings.</summary>
    public RenderTarget2D ColorBuffer { get; private set; }

    /// <summary>The light, before it is multiplied with the colors.</summary>
    public RenderTarget2D LightBuffer { get; private set; }

    /// <summary>The surface directions of everything drawn.</summary>
    public RenderTarget2D NormalBuffer { get; private set; }

    /// <summary>
    /// How blurry shadow edges are, as a fraction of a light's radius (0 is razor sharp, 0.2 is very soft).
    /// Soft shadows draw each light <see cref="ShadowSamples"/> times, so they cost more.
    /// </summary>
    public float ShadowSoftness { get; set; } = 0.03f;

    /// <summary>How many passes a soft shadow uses per light. More is smoother and slower. Minimum 2.</summary>
    public int ShadowSamples { get; set; } = 5;

    /// <summary>Lights drawn in the last <see cref="DrawLights"/> call (the others were off or off-screen).</summary>
    public int LightsDrawn { get; private set; }

    /// <summary>Shadow edges sent to the GPU in the last <see cref="DrawLights"/> call, counted once per light.</summary>
    public int ShadowEdgesDrawn { get; private set; }

    /// <summary>Makes a renderer the size of the virtual screen (or the window when there is none).</summary>
    public DeferredRenderer() : this(Core.Screen.Width, Core.Screen.Height) { }

    public DeferredRenderer(int width, int height)
    {
        CreateBuffers(width, height);

        _stencilShadowExclude = new DepthStencilState
        {
            StencilEnable = true,
            StencilFunction = CompareFunction.Always,
            ReferenceStencil = 0,
            StencilPass = StencilOperation.Replace,
            DepthBufferEnable = false
        };

        _stencilWrite = new DepthStencilState
        {
            StencilEnable = true,
            StencilFunction = CompareFunction.LessEqual,       // 1 <= buffer: not an excluded (0) pixel
            StencilPass = StencilOperation.IncrementSaturation, // 1 becomes 2: in shadow
            ReferenceStencil = 1,
            DepthBufferEnable = false
        };

        _stencilTest = new DepthStencilState
        {
            StencilEnable = true,
            StencilFunction = CompareFunction.GreaterEqual,    // 1 >= buffer: lit (0 or 1), not shadowed (2+)
            ReferenceStencil = 1,
            StencilPass = StencilOperation.Keep,
            DepthBufferEnable = false
        };

        _shadowBlendState = new BlendState { ColorWriteChannels = ColorWriteChannels.None };
    }

    private void CreateBuffers(int width, int height)
    {
        var device = Core.GraphicsDevice;

        ColorBuffer = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None);
        NormalBuffer = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None);
        LightBuffer = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
    }

    /// <summary>Recreates the buffers at a new size. Call when the virtual screen changes size.</summary>
    public void Resize(int width, int height)
    {
        if (width == ColorBuffer.Width && height == ColorBuffer.Height) return;

        ColorBuffer.Dispose();
        NormalBuffer.Dispose();
        LightBuffer.Dispose();
        CreateBuffers(width, height);
    }

    // ------------------------------------------------------------ Passes

    /// <summary>Everything drawn after this goes to the color buffer (COLOR0) and the normal buffer (COLOR1).</summary>
    public void StartColorPhase()
    {
        // Remember where we were drawing (the virtual screen, normally) so Finish can go back there.
        _previousTargets = Core.GraphicsDevice.GetRenderTargets();

        Core.GraphicsDevice.SetRenderTargets(new RenderTargetBinding(ColorBuffer), new RenderTargetBinding(NormalBuffer));
        Core.GraphicsDevice.Clear(Color.Transparent);
    }

    /// <summary>Goes back to the render target that was active at <see cref="StartColorPhase"/>.</summary>
    public void Finish()
    {
        if (_previousTargets.Length == 0)
            Core.GraphicsDevice.SetRenderTarget(null);
        else
            Core.GraphicsDevice.SetRenderTargets(_previousTargets);
    }

    /// <summary>Clears the light buffer and draws to it.</summary>
    public void StartLightPhase()
    {
        Core.GraphicsDevice.SetRenderTarget(LightBuffer);
        Core.GraphicsDevice.Clear(Color.Black);
    }

    /// <summary>
    /// Draws every light into the light buffer. Lights and casters are in world space; <paramref name="view"/> is
    /// the camera's view matrix (or null when they are in screen space).
    /// </summary>
    /// <param name="lights">The lights.</param>
    /// <param name="shadowCasters">The casters, or null for a frame without shadows.</param>
    /// <param name="prepareStencil">
    /// Optional. Called before each light's shadows are drawn, with a blend state that writes no color and a
    /// stencil state that writes 0. Draw anything that must never be in shadow (a lamp post, the thing that
    /// carries the light) with them, in screen space.
    /// </param>
    /// <param name="view">The camera's view matrix.</param>
    public void DrawLights(List<PointLight> lights, List<ShadowCaster> shadowCasters, Action<BlendState, DepthStencilState> prepareStencil, Matrix? view = null)
    {
        LightsDrawn = 0;
        ShadowEdgesDrawn = 0;

        Matrix viewMatrix = view ?? Matrix.Identity;
        float zoom = MathF.Sqrt(viewMatrix.M11 * viewMatrix.M11 + viewMatrix.M12 * viewMatrix.M12);
        var bounds = new Rectangle(0, 0, LightBuffer.Width, LightBuffer.Height);
        var screenSize = new Vector2(bounds.Width, bounds.Height);

        StartLightPhase();
        BuildEdges(shadowCasters, viewMatrix, screenSize);

        var spriteBatch = Core.SpriteBatch;
        var lightMaterial = Core.PointLightMaterial;
        var hullMaterial = Core.ShadowHullMaterial;
        lightMaterial.SetParameter("ScreenSize", screenSize);

        foreach (var light in lights)
        {
            if (light == null || !light.Enabled) continue;

            float intensity = light.EffectiveIntensity;
            if (intensity <= 0f || light.Radius <= 0) continue;

            Vector2 center = Vector2.Transform(light.Position, viewMatrix);
            float radius = light.Radius * zoom;

            var rect = new Rectangle(
                (int)MathF.Floor(center.X - radius), (int)MathF.Floor(center.Y - radius),
                (int)MathF.Ceiling(radius * 2f), (int)MathF.Ceiling(radius * 2f));
            Rectangle clipped = Rectangle.Intersect(rect, bounds);
            if (clipped.IsEmpty) continue;

            LightsDrawn++;

            // Soft shadows: blur by drawing the light several times, each time with the shadows cast from a
            // slightly different spot on a small disc around the light, at a share of the brightness.
            float lightSize = Math.Clamp(ShadowSoftness, 0f, 1f) * radius;
            bool hasShadows = light.CastShadows && CollectVisibleEdges(center, radius + lightSize);
            int samples = hasShadows && lightSize > 0.5f ? Math.Max(2, ShadowSamples) : 1;

            light.SetShaderParameters(lightMaterial, center, radius, zoom, viewMatrix, intensity / samples);

            for (int s = 0; s < samples; s++)
            {
                // Stencil back to 1 ("lit"). Also needed without shadows, so nothing stale from a previous light remains.
                Core.GraphicsDevice.Clear(ClearOptions.Stencil, Color.Black, 0, 1);

                if (hasShadows)
                {
                    prepareStencil?.Invoke(_shadowBlendState, _stencilShadowExclude);

                    Vector2 origin = center;
                    if (samples > 1 && s > 0)
                    {
                        float angle = MathHelper.TwoPi * (s - 1) / (samples - 1);
                        origin += lightSize * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    }

                    hullMaterial.SetParameter("LightPosition", origin);
                    spriteBatch.Begin(
                        depthStencilState: _stencilWrite,
                        effect: hullMaterial.Effect,
                        blendState: _shadowBlendState,
                        rasterizerState: RasterizerState.CullNone);

                    foreach (int index in _visibleEdges)
                    {
                        var edge = _edges[index];
                        spriteBatch.Draw(Core.Pixel, edge.A, edge.Packed);
                    }

                    spriteBatch.End();
                }

                // The light itself: the normal buffer is the sprite, so the shader sees every pixel's normal.
                // The source rectangle matches the screen position, so texture coordinates are screen coordinates.
                spriteBatch.Begin(
                    samplerState: SamplerState.PointClamp,
                    depthStencilState: _stencilTest,
                    effect: lightMaterial.Effect,
                    blendState: BlendState.Additive);
                spriteBatch.Draw(NormalBuffer, clipped, clipped, Color.White);
                spriteBatch.End();
            }

            if (hasShadows) ShadowEdgesDrawn += _visibleEdges.Count;
        }
    }

    /// <summary>Multiplies the color buffer by the light buffer and the ambient light, onto the current target.</summary>
    /// <param name="ambientColor">The color of the light that is everywhere.</param>
    /// <param name="ambientIntensity">0 is black without lights, 1 is fully lit.</param>
    public void DrawComposite(Color ambientColor, float ambientIntensity = 0.4f)
    {
        var material = Core.DeferredCompositeMaterial;
        material.SetParameter("AmbientLight", ambientIntensity);
        material.SetParameter("AmbientColor", ambientColor.ToVector3());
        material.SetParameter("LightBuffer", LightBuffer);

        Core.SpriteBatch.Begin(samplerState: SamplerState.PointClamp, effect: material.Effect);
        Core.SpriteBatch.Draw(ColorBuffer, new Rectangle(0, 0, ColorBuffer.Width, ColorBuffer.Height), Color.White);
        Core.SpriteBatch.End();
    }

    /// <summary>Composite with white ambient light.</summary>
    public void DrawComposite(float ambient = 0.4f) => DrawComposite(Color.White, ambient);

    /// <summary>Shows the three buffers in the corners of the screen.</summary>
    public void DebugDraw()
    {
        int w = ColorBuffer.Width / 2, h = ColorBuffer.Height / 2;

        var colorBorder = new Rectangle(0, 0, w, h);
        var lightBorder = new Rectangle(w, 0, w, h);
        var normalBorder = new Rectangle(0, h, w, h);

        Rectangle Inset(Rectangle r) { r.Inflate(-8, -8); return r; }

        var sb = Core.SpriteBatch;
        sb.Begin();
        sb.Draw(Core.Pixel, colorBorder, Color.MonoGameOrange);
        sb.Draw(ColorBuffer, Inset(colorBorder), Color.White);
        sb.Draw(Core.Pixel, lightBorder, Color.CornflowerBlue);
        sb.Draw(LightBuffer, Inset(lightBorder), Color.White);
        sb.Draw(Core.Pixel, normalBorder, Color.MintCream);
        sb.Draw(NormalBuffer, Inset(normalBorder), Color.White);
        sb.End();
    }

    // ------------------------------------------------------------ Shadow edges

    // Turns every caster into screen-space edges once per frame. All lights share them.
    private void BuildEdges(List<ShadowCaster> casters, Matrix view, Vector2 screenSize)
    {
        _edges.Clear();
        if (casters == null) return;

        foreach (var caster in casters)
        {
            int count = caster?.Points?.Count ?? 0;
            if (count < 2) continue;

            _transformed.Clear();
            for (int i = 0; i < count; i++)
                _transformed.Add(Vector2.Transform(caster.GetWorldPoint(i), view));

            for (int i = 0; i < count; i++)
            {
                Vector2 a = _transformed[i];
                Vector2 b = _transformed[(i + 1) % count];

                _edges.Add(new ShadowEdge
                {
                    A = a,
                    B = b,
                    Packed = PointLight.PackVector2_SNorm((b - a) / screenSize)
                });
            }
        }
    }

    // Picks the edges that can put a shadow inside a light's disc. A shadow always points away from the
    // light, so an edge that lies beyond the radius can only shadow what is even farther out.
    private bool CollectVisibleEdges(Vector2 center, float reach)
    {
        _visibleEdges.Clear();
        float reachSquared = reach * reach;

        for (int i = 0; i < _edges.Count; i++)
        {
            var e = _edges[i];
            if (DistanceSquaredToSegment(center, e.A, e.B) <= reachSquared)
                _visibleEdges.Add(i);
        }

        return _visibleEdges.Count > 0;
    }

    private static float DistanceSquaredToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lengthSquared = ab.LengthSquared();
        float t = lengthSquared > 0f ? MathHelper.Clamp(Vector2.Dot(p - a, ab) / lengthSquared, 0f, 1f) : 0f;
        return Vector2.DistanceSquared(p, a + ab * t);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        ColorBuffer?.Dispose();
        LightBuffer?.Dispose();
        NormalBuffer?.Dispose();
        _stencilWrite.Dispose();
        _stencilTest.Dispose();
        _stencilShadowExclude.Dispose();
        _shadowBlendState.Dispose();
    }
}
