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

    // The edges of one caster are a run in _edges, with the caster's bounding box so a light can skip it whole.
    private struct CasterRange
    {
        public int Start;
        public int Count;
        public Vector2 Min;
        public Vector2 Max;
    }

    private readonly List<ShadowEdge> _edges = new();
    private readonly List<CasterRange> _casterRanges = new();
    private readonly List<int> _candidateEdges = new();   // edges within reach of the current light
    private readonly List<int> _visibleEdges = new();     // ...that face away from the light (per soft-shadow sample)
    private readonly List<Vector2> _transformed = new();
    private readonly RasterizerState _hullRasterizer;

    // Contact shadows (the soft dark halo around objects' bases)
    private readonly DepthStencilState _stencilFootprint;
    private readonly DepthStencilState _stencilOutsideFootprint;
    private readonly BlendState _maxBlendState;
    private BasicEffect _fillEffect;
    private Texture2D _edgeGradient;
    private Texture2D _cornerBlob;
    private VertexPositionColor[] _fillVertices = new VertexPositionColor[192];
    private bool _contactShadowsDrawn;
    private float _fillUsed;   // light pixels shaded so far this frame, for ShadowFillBudget

    private RenderTargetBinding[] _previousTargets = Array.Empty<RenderTargetBinding>();
    private bool _disposed;

    /// <summary>The unlit sprite drawings.</summary>
    public RenderTarget2D ColorBuffer { get; private set; }

    /// <summary>The light, before it is multiplied with the colors.</summary>
    public RenderTarget2D LightBuffer { get; private set; }

    /// <summary>The surface directions of everything drawn.</summary>
    public RenderTarget2D NormalBuffer { get; private set; }

    /// <summary>How close to each shadow caster the contact shadow is (0 where it touches, 1 at its edge). See <see cref="DrawContactShadows"/>.</summary>
    public RenderTarget2D OcclusionBuffer { get; private set; }

    /// <summary>
    /// How far the soft dark halo around every shadow caster reaches, in world pixels. The halo is there with
    /// or without lights, and sits on the floor around the base of the object. 0 turns it off.
    /// </summary>
    public float ContactShadowSize { get; set; } = 18f;

    /// <summary>How dark the halo is where it touches the object: 0 is invisible, 1 is black. Default 0.55; 0 turns it off.</summary>
    public float ContactShadowStrength { get; set; } = 0.55f;

    /// <summary>
    /// How blurry shadow edges are, as a fraction of a light's radius (0 is razor sharp, 0.2 is very soft).
    /// Soft shadows draw each light <see cref="ShadowSamples"/> times, so they cost more.
    /// </summary>
    public float ShadowSoftness { get; set; } = 0.03f;

    /// <summary>
    /// How many passes a soft shadow uses per light, at most. More is smoother and slower. Minimum 2.
    /// Small lights need fewer passes to look smooth and use fewer than this.
    /// </summary>
    public int ShadowSamples { get; set; } = 5;

    /// <summary>
    /// How dark shadows are: 1 is solid (nothing of the light gets through), lower values let some light through
    /// in an ordered dither pattern. Default 1.
    /// </summary>
    public float ShadowIntensity { get; set; } = 1f;

    /// <summary>
    /// Fades a shadow out toward its far end, as a fraction of the shadow's length: 0 (default) keeps shadows
    /// solid all the way to the edge of the light, 0.5 fades them over the last half. A shadow can never reach
    /// beyond its light's radius anyway, because the light itself has faded to nothing there.
    /// </summary>
    public float ShadowFade { get; set; } = 0f;

    /// <summary>Lights drawn in the last <see cref="DrawLights"/> call (the others were off or off-screen).</summary>
    public int LightsDrawn { get; private set; }

    /// <summary>
    /// A limit on how much soft-shadow work a frame may do, in screens' worth of light pixels (a light that
    /// covers the whole screen and is drawn 5 times counts as 5). Once it is used up, the remaining lights
    /// get fewer soft-shadow passes, down to one (a hard shadow edge). Zooming in makes every light cover more
    /// pixels, so this keeps the frame rate from collapsing. 0 means no limit. Default 6.
    /// </summary>
    public float ShadowFillBudget { get; set; } = 6f;

    /// <summary>Times the light shader ran over a light's area in the last <see cref="DrawLights"/> call. This is what costs frame time.</summary>
    public int LightPasses { get; private set; }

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

        // Hulls are huge quads. The scissor rectangle keeps them to the part of the screen the light covers.
        _hullRasterizer = new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true };

        // Contact shadows: the footprint of every caster is marked in the stencil buffer, and the halo is then
        // drawn only outside the marked shapes, so it never darkens the object itself.
        _stencilFootprint = new DepthStencilState
        {
            StencilEnable = true,
            StencilFunction = CompareFunction.Always,
            ReferenceStencil = 1,
            StencilPass = StencilOperation.Replace,
            DepthBufferEnable = false
        };

        _stencilOutsideFootprint = new DepthStencilState
        {
            StencilEnable = true,
            StencilFunction = CompareFunction.Equal,
            ReferenceStencil = 0,
            StencilPass = StencilOperation.Keep,
            DepthBufferEnable = false
        };

        // Where halos overlap (neighbouring walls) the darker one wins, instead of adding up to black.
        // BlendFunction.Max is not available on every mobile GPU (MonoGame throws when it is applied), so there
        // the overlap uses "screen" blending instead: result = src + dest * (1 - src). It also never goes past
        // full strength and looks almost the same, only a little darker where two halos cross.
        _maxBlendState = Core.IsMobile
            ? new BlendState
            {
                ColorSourceBlend = Blend.One,
                ColorDestinationBlend = Blend.InverseSourceColor,
                AlphaSourceBlend = Blend.One,
                AlphaDestinationBlend = Blend.InverseSourceAlpha
            }
            : new BlendState
            {
                ColorBlendFunction = BlendFunction.Max,
                AlphaBlendFunction = BlendFunction.Max,
                ColorSourceBlend = Blend.One,
                ColorDestinationBlend = Blend.One,
                AlphaSourceBlend = Blend.One,
                AlphaDestinationBlend = Blend.One
            };

        _fillEffect = new BasicEffect(Core.GraphicsDevice) { VertexColorEnabled = true };
        _edgeGradient = CreateFalloffTexture(64, 1, radial: false);
        _cornerBlob = CreateFalloffTexture(64, 64, radial: true);
    }

    // A texture that is 1 at the start (the left edge, or the center) and falls smoothly to 0 at the end.
    private static Texture2D CreateFalloffTexture(int width, int height, bool radial)
    {
        var texture = new Texture2D(Core.GraphicsDevice, width, height);
        var pixels = new Color[width * height];

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float t;
                if (radial)
                {
                    float dx = (x + 0.5f) / width * 2f - 1f;
                    float dy = (y + 0.5f) / height * 2f - 1f;
                    t = MathF.Sqrt(dx * dx + dy * dy);
                }
                else
                {
                    t = x / (float)(width - 1);
                }

                float v = MathHelper.Clamp(1f - t, 0f, 1f);
                v *= v;
                byte b = (byte)(v * 255f + 0.5f);
                pixels[y * width + x] = new Color(b, b, b, b);
            }
        }

        texture.SetData(pixels);
        return texture;
    }

    private void CreateBuffers(int width, int height)
    {
        var device = Core.GraphicsDevice;

        ColorBuffer = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None);
        NormalBuffer = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None);
        LightBuffer = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
        OcclusionBuffer = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
    }

    /// <summary>Recreates the buffers at a new size. Call when the virtual screen changes size.</summary>
    public void Resize(int width, int height)
    {
        if (width == ColorBuffer.Width && height == ColorBuffer.Height) return;

        ColorBuffer.Dispose();
        NormalBuffer.Dispose();
        LightBuffer.Dispose();
        OcclusionBuffer.Dispose();
        CreateBuffers(width, height);
    }

    // ------------------------------------------------------------ Passes

    /// <summary>
    /// True: the world is drawn once and the sprite shader writes the color buffer and the normal buffer at the
    /// same time (multiple render targets). False: the world is drawn twice, once into each buffer, which works on
    /// every GPU. Default: true on desktop, false on Android and iOS, where multiple render targets are not
    /// available on all devices. See <see cref="LightingSystem.Render"/>.
    /// </summary>
    public bool UseMultipleRenderTargets { get; set; } = !Core.IsMobile;

    /// <summary>
    /// Starts the geometry phase. Everything drawn after this goes to the color buffer, and also to the normal
    /// buffer when <see cref="UseMultipleRenderTargets"/> is true. Otherwise call <see cref="StartNormalPhase"/>
    /// afterwards and draw the world again.
    /// </summary>
    public void StartColorPhase()
    {
        // Remember where we were drawing (the virtual screen, normally) so Finish can go back there.
        _previousTargets = Core.GraphicsDevice.GetRenderTargets();

        if (UseMultipleRenderTargets)
            Core.GraphicsDevice.SetRenderTargets(new RenderTargetBinding(ColorBuffer), new RenderTargetBinding(NormalBuffer));
        else
            Core.GraphicsDevice.SetRenderTarget(ColorBuffer);

        Core.GraphicsDevice.Clear(Color.Transparent);
    }

    /// <summary>
    /// Second geometry phase, only used when <see cref="UseMultipleRenderTargets"/> is false: everything drawn
    /// after this goes to the normal buffer. Does not change where <see cref="Finish"/> returns to.
    /// </summary>
    public void StartNormalPhase()
    {
        Core.GraphicsDevice.SetRenderTarget(NormalBuffer);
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

        LightPasses = 0;
        _fillUsed = 0f;
        float screenArea = bounds.Width * (float)bounds.Height;

        StartLightPhase();

        // Stencil to "lit" once. After this it only needs clearing when a shadow (or prepareStencil) has drawn into it.
        Core.GraphicsDevice.Clear(ClearOptions.Stencil, Color.Black, 0, 1);
        bool stencilDirty = false;

        BuildEdges(shadowCasters, viewMatrix, screenSize);

        var spriteBatch = Core.SpriteBatch;
        var device = Core.GraphicsDevice;
        var lightMaterial = Core.PointLightMaterial;
        var hullMaterial = Core.ShadowHullMaterial;
        lightMaterial.SetParameter("ScreenSize", screenSize);

        // The hull shader decodes edges as fractions of the screen, so it needs the size too.
        hullMaterial.SetParameter("ScreenSize", screenSize);

        // The hull shader replaces SpriteBatch's vertex shader, so it must do the pixel -> screen projection
        // itself, and nothing else hands it that matrix. Without it every hull collapses to nothing and no
        // shadow is ever drawn. This is the same matrix SpriteBatch uses for a render target this size.
        hullMaterial.SetParameter("MatrixTransform",
            Matrix.CreateOrthographicOffCenter(0, bounds.Width, bounds.Height, 0, 0, -1));
        hullMaterial.SetParameter("ShadowIntensity", Math.Clamp(ShadowIntensity, 0f, 1f));
        hullMaterial.SetParameter("ShadowFade", Math.Clamp(ShadowFade, 0f, 1f));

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
            float reach = radius + lightSize;
            bool hasShadows = light.CastShadows && CollectCandidateEdges(center, reach);

            // Soft shadows draw the whole light again for every sample, so only do it when this light really has
            // a shadow to blur: some edge facing away from it. Otherwise one pass gives the same picture.
            // A small light has a narrow blur, which needs fewer passes to look smooth.
            int samples = 1;
            if (hasShadows)
            {
                CollectBackFacingEdges(center);
                if (_visibleEdges.Count > 0 && lightSize > 0.5f)
                    samples = Math.Clamp(2 + (int)(lightSize * 0.5f), 2, Math.Max(2, ShadowSamples));
            }

            // Stay inside the frame's fill budget: zoomed in, one light can cover the whole screen.
            float area = Math.Max(1, clipped.Width * clipped.Height);
            if (samples > 1 && ShadowFillBudget > 0f)
            {
                int affordable = (int)((ShadowFillBudget * screenArea - _fillUsed) / area);
                samples = Math.Clamp(affordable, 1, samples);
            }
            _fillUsed += area * samples;
            LightPasses += samples;

            light.SetShaderParameters(lightMaterial, center, radius, zoom, viewMatrix, intensity / samples);

            if (hasShadows)
            {
                // Long enough that a shadow always runs past the edge of the light, where the light is zero anyway.
                hullMaterial.SetParameter("ShadowLength", reach * 1.5f);
                device.ScissorRectangle = clipped;
            }

            for (int s = 0; s < samples; s++)
            {
                // Stencil back to 1 ("lit"), but only if something wrote to it since the last clear.
                if (stencilDirty)
                {
                    device.Clear(ClearOptions.Stencil, Color.Black, 0, 1);
                    stencilDirty = false;
                }

                if (hasShadows)
                {
                    Vector2 origin = center;
                    if (samples > 1 && s > 0)
                    {
                        float angle = MathHelper.TwoPi * (s - 1) / (samples - 1);
                        origin += lightSize * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    }

                    // Only edges that face away from this spot on the light can cast a shadow.
                    CollectBackFacingEdges(origin);
                    if (s == 0) ShadowEdgesDrawn += _visibleEdges.Count;

                    if (_visibleEdges.Count > 0)
                    {
                        stencilDirty = true;
                        prepareStencil?.Invoke(_shadowBlendState, _stencilShadowExclude);

                        hullMaterial.SetParameter("LightPosition", origin);
                        spriteBatch.Begin(
                            depthStencilState: _stencilWrite,
                            effect: hullMaterial.Effect,
                            blendState: _shadowBlendState,
                            rasterizerState: _hullRasterizer);

                        foreach (int index in _visibleEdges)
                        {
                            var edge = _edges[index];
                            spriteBatch.Draw(Core.Pixel, edge.A, edge.Packed);
                        }

                        spriteBatch.End();
                    }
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
        }

        device.ScissorRectangle = bounds;
    }

    /// <summary>
    /// Draws the soft dark halo around every shadow caster into <see cref="OcclusionBuffer"/>. The composite
    /// darkens the picture by it, lit or not. It is what makes an object look like it sits on the floor,
    /// and it works without any light. Call it after <see cref="DrawLights"/> and before <see cref="DrawComposite(Color, float)"/>.
    /// </summary>
    /// <param name="shadowCasters">The casters, or null for none.</param>
    /// <param name="view">The camera's view matrix (or null when the casters are in screen space).</param>
    public void DrawContactShadows(List<ShadowCaster> shadowCasters, Matrix? view = null)
    {
        _contactShadowsDrawn = false;
        if (shadowCasters == null || ContactShadowStrength <= 0f || ContactShadowSize <= 0f) return;

        var device = Core.GraphicsDevice;
        Matrix viewMatrix = view ?? Matrix.Identity;
        float zoom = MathF.Sqrt(viewMatrix.M11 * viewMatrix.M11 + viewMatrix.M12 * viewMatrix.M12);
        float size = ContactShadowSize * zoom;
        int width = OcclusionBuffer.Width, height = OcclusionBuffer.Height;
        var screenSize = new Vector2(width, height);

        BuildEdges(shadowCasters, viewMatrix, screenSize);
        if (_casterRanges.Count == 0) return;

        device.SetRenderTarget(OcclusionBuffer);
        device.Clear(ClearOptions.Target | ClearOptions.Stencil, Color.Black, 0f, 0);

        // Pass 1: mark the footprint of every caster in the stencil buffer (no color).
        int vertexCount = 0;
        for (int c = 0; c < _casterRanges.Count; c++)
        {
            CasterRange range = _casterRanges[c];
            if (range.Max.X + size < 0 || range.Max.Y + size < 0 || range.Min.X - size > width || range.Min.Y - size > height)
                continue;

            // A fan from the middle covers any convex shape (boxes, regular polygons) exactly.
            Vector2 middle = (range.Min + range.Max) * 0.5f;
            if (vertexCount + range.Count * 3 > _fillVertices.Length)
                Array.Resize(ref _fillVertices, Math.Max(_fillVertices.Length * 2, vertexCount + range.Count * 3));

            for (int i = range.Start; i < range.Start + range.Count; i++)
            {
                var e = _edges[i];
                _fillVertices[vertexCount++] = new VertexPositionColor(new Vector3(middle, 0f), Color.White);
                _fillVertices[vertexCount++] = new VertexPositionColor(new Vector3(e.A, 0f), Color.White);
                _fillVertices[vertexCount++] = new VertexPositionColor(new Vector3(e.B, 0f), Color.White);
            }
        }

        if (vertexCount == 0) return;

        _fillEffect.Projection = Matrix.CreateOrthographicOffCenter(0, width, height, 0, 0, 1);
        device.BlendState = _shadowBlendState;
        device.DepthStencilState = _stencilFootprint;
        device.RasterizerState = RasterizerState.CullNone;
        _fillEffect.CurrentTechnique.Passes[0].Apply();
        device.DrawUserPrimitives(PrimitiveType.TriangleList, _fillVertices, 0, vertexCount / 3);

        // Pass 2: the halo. Each edge gets a strip that fades out away from the object, and each corner a round
        // blob, so the halo is smooth around bends. Only pixels outside every footprint are written.
        var spriteBatch = Core.SpriteBatch;
        spriteBatch.Begin(
            samplerState: SamplerState.LinearClamp,
            depthStencilState: _stencilOutsideFootprint,
            blendState: _maxBlendState);

        Vector2 blobOrigin = new(_cornerBlob.Width * 0.5f, _cornerBlob.Height * 0.5f);
        float blobScale = size * 2f / _cornerBlob.Width;

        for (int c = 0; c < _casterRanges.Count; c++)
        {
            CasterRange range = _casterRanges[c];
            if (range.Max.X + size < 0 || range.Max.Y + size < 0 || range.Min.X - size > width || range.Min.Y - size > height)
                continue;

            for (int i = range.Start; i < range.Start + range.Count; i++)
            {
                var e = _edges[i];
                Vector2 d = e.B - e.A;
                float length = d.Length();
                if (length < 0.01f) continue;
                d /= length;

                // The edges run clockwise on the screen, so "outside" is on the right of the direction of travel.
                // Turning the strip by the outward direction makes its x axis point away from the object and its
                // y axis run along the edge.
                Vector2 outward = new(d.Y, -d.X);
                float rotation = MathF.Atan2(outward.Y, outward.X);

                spriteBatch.Draw(_edgeGradient, e.A, null, Color.White, rotation, Vector2.Zero,
                    new Vector2(size / _edgeGradient.Width, length), SpriteEffects.None, 0f);
                spriteBatch.Draw(_cornerBlob, e.A, null, Color.White, 0f, blobOrigin, blobScale, SpriteEffects.None, 0f);
            }
        }

        spriteBatch.End();
        _contactShadowsDrawn = true;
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
        material.SetParameter("OcclusionBuffer", OcclusionBuffer);
        material.SetParameter("ContactShadowStrength", _contactShadowsDrawn ? Math.Clamp(ContactShadowStrength, 0f, 1f) : 0f);
        _contactShadowsDrawn = false;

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
        _casterRanges.Clear();
        if (casters == null) return;

        foreach (var caster in casters)
        {
            int count = caster?.Points?.Count ?? 0;
            if (count < 2 || !caster.Enabled) continue;

            _transformed.Clear();
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            for (int i = 0; i < count; i++)
            {
                Vector2 p = Vector2.Transform(caster.GetWorldPoint(i), view);
                _transformed.Add(p);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }

            // The hull shader expects the points to run clockwise on the screen. Turn a shape that was drawn
            // the other way around, so a caster works whichever way its points were listed.
            float area = 0f;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = _transformed[i], b = _transformed[(i + 1) % count];
                area += a.X * b.Y - b.X * a.Y;
            }
            bool reverse = area < 0f;

            int start = _edges.Count;
            for (int i = 0; i < count; i++)
            {
                int from = reverse ? count - 1 - i : i;
                int to = reverse ? count - 1 - (i + 1) % count : (i + 1) % count;
                AddEdge(_transformed[from], _transformed[to], screenSize);
            }

            if (_edges.Count > start)
                _casterRanges.Add(new CasterRange { Start = start, Count = _edges.Count - start, Min = min, Max = max });
        }
    }

    private void AddEdge(Vector2 a, Vector2 b, Vector2 screenSize)
    {
        Vector2 d = b - a;
        if (d.LengthSquared() < 0.01f) return;

        // An edge travels to the shader as a fraction of the screen, which only holds up to one screen across.
        // A longer edge (a long wall, zoomed in) is cut into pieces.
        int pieces = (int)MathF.Ceiling(MathF.Max(
            MathF.Abs(d.X) / (screenSize.X * 0.9f),
            MathF.Abs(d.Y) / (screenSize.Y * 0.9f)));
        pieces = Math.Clamp(pieces, 1, 64);

        Vector2 step = d / pieces;
        for (int k = 0; k < pieces; k++)
        {
            Vector2 from = a + step * k;
            Vector2 to = k == pieces - 1 ? b : from + step;
            _edges.Add(new ShadowEdge
            {
                A = from,
                B = to,
                Packed = PointLight.PackVector2_SNorm((to - from) / screenSize)
            });
        }
    }

    // Picks the edges that can put a shadow inside a light's disc. A shadow always points away from the
    // light, so an edge that lies beyond the radius can only shadow what is even farther out.
    // Whole casters whose bounding box is out of reach are skipped without looking at their edges.
    private bool CollectCandidateEdges(Vector2 center, float reach)
    {
        _candidateEdges.Clear();
        float reachSquared = reach * reach;

        for (int c = 0; c < _casterRanges.Count; c++)
        {
            CasterRange range = _casterRanges[c];

            float dx = MathF.Max(MathF.Max(range.Min.X - center.X, 0f), center.X - range.Max.X);
            float dy = MathF.Max(MathF.Max(range.Min.Y - center.Y, 0f), center.Y - range.Max.Y);
            if (dx * dx + dy * dy > reachSquared) continue;

            for (int i = range.Start; i < range.Start + range.Count; i++)
            {
                var e = _edges[i];
                if (DistanceSquaredToSegment(center, e.A, e.B) <= reachSquared)
                    _candidateEdges.Add(i);
            }
        }

        return _candidateEdges.Count > 0;
    }

    // From the candidates, keeps the edges that face away from the light: they are the back of an object,
    // and the shadow starts there. This is the same test the hull shader makes; doing it here means the GPU
    // is never sent an edge that would be thrown away.
    private void CollectBackFacingEdges(Vector2 origin)
    {
        _visibleEdges.Clear();

        foreach (int i in _candidateEdges)
        {
            var e = _edges[i];
            Vector2 d = e.B - e.A;
            float alignment = -d.Y * (origin.X - e.A.X) + d.X * (origin.Y - e.A.Y);
            if (alignment >= 0f) _visibleEdges.Add(i);
        }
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
        _hullRasterizer.Dispose();
        OcclusionBuffer?.Dispose();
        _stencilFootprint.Dispose();
        _stencilOutsideFootprint.Dispose();
        _maxBlendState.Dispose();
        _fillEffect?.Dispose();
        _edgeGradient?.Dispose();
        _cornerBlob?.Dispose();
    }
}