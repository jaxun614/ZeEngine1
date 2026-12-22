using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ZeEngine.Graphics;

/// <summary>
/// Everything a scene needs for 2D lighting in one place: the lights, the shadow casters, the ambient
/// light, and the render passes that turn them into a lit picture. It wraps <see cref="DeferredRenderer"/>.
///
/// <code>
/// // Initialize
/// _lighting = new LightingSystem { AmbientColor = new Color(60, 70, 120), AmbientIntensity = 0.5f };
/// _lighting.Lights.Add(new PointLight { Position = new Vector2(300, 200), Color = Color.Orange });
/// _lighting.Casters.Add(ShadowCaster.Box(new Rectangle(400, 300, 64, 64)));
///
/// // Update
/// _lighting.Update(dt);
///
/// // Draw: everything inside the callback is drawn into the lighting buffers
/// _lighting.Render(camera.GetViewMatrix(), () =>
/// {
///     _lighting.BeginSprites(Core.SpriteBatch, camera.GetViewMatrix(), floorNormals);
///     Core.SpriteBatch.Draw(floor, Vector2.Zero, Color.White);
///     Core.SpriteBatch.End();
/// });
/// </code>
///
/// Sprites that should be lit must be drawn with <see cref="BeginSprites"/> (it picks the shader that writes
/// the normal buffer). Anything drawn with a normal <c>SpriteBatch.Begin</c> inside the callback ends up
/// in the color buffer only and gets no normals, so it is not lit properly.
/// </summary>
public sealed class LightingSystem : IDisposable
{
    private readonly bool _ownsRenderer;

    // True while the geometry callback runs for a lit frame. With lighting off, BeginSprites draws plain.
    private bool _drawingLitGeometry;

    // Which technique of the sprite shader BeginSprites uses: one that writes both buffers, or just one of them.
    private enum GeometryPass { Both, Color, Normal }
    private GeometryPass _pass = GeometryPass.Both;

    /// <summary>The renderer doing the work. Use it for the debug view and for settings like soft shadows.</summary>
    public DeferredRenderer Renderer { get; }

    /// <summary>The lights. Add and remove freely; the list is read every frame.</summary>
    public List<PointLight> Lights { get; } = new();

    /// <summary>The shapes that block light.</summary>
    public List<ShadowCaster> Casters { get; } = new();

    /// <summary>The color of the light that is everywhere. Dark blue is a night, orange is dusk.</summary>
    public Color AmbientColor { get; set; } = Color.White;

    /// <summary>How strong the ambient light is: 0 is pitch black without lights, 1 is fully lit.</summary>
    public float AmbientIntensity { get; set; } = 0.4f;

    /// <summary>When false the scene is drawn fully lit, with no lights or shadows at all. Handy for comparing.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>When false, no light casts shadows (casters are ignored). Lights are unaffected otherwise.</summary>
    public bool ShadowsEnabled { get; set; } = true;

    /// <summary>
    /// The exception text from the first lit frame that failed, or null. When a lit frame throws (a GPU feature the
    /// device lacks, for example) the system logs it, switches itself to drawing the world unlit from then on, and
    /// keeps the game running. Show this on screen to find out what went wrong on a device you cannot attach to.
    /// </summary>
    public string LastError { get; private set; }

    /// <summary>Creates a lighting system with its own renderer. Needs the graphics device, so create it in a scene's Initialize or later.</summary>
    public LightingSystem() : this(new DeferredRenderer(), ownsRenderer: true) { }

    /// <summary>Wraps a renderer you made yourself. The caller stays in charge of disposing it.</summary>
    public LightingSystem(DeferredRenderer renderer) : this(renderer, ownsRenderer: false) { }

    private LightingSystem(DeferredRenderer renderer, bool ownsRenderer)
    {
        Renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _ownsRenderer = ownsRenderer;
    }

    /// <summary>Advances the animation of every light (flicker, pulse). Call once per update.</summary>
    /// <param name="deltaSeconds">Frame time in seconds.</param>
    public void Update(float deltaSeconds)
    {
        foreach (var light in Lights)
            light?.Update(deltaSeconds);
    }

    /// <summary>
    /// Starts a <see cref="SpriteBatch"/> batch whose sprites are written to the color buffer and the
    /// normal buffer. Call <c>spriteBatch.End()</c> yourself when done. Use it inside the callback of
    /// <see cref="Render"/>.
    /// </summary>
    /// <param name="spriteBatch">The batch to start.</param>
    /// <param name="view">The camera's view matrix, or null when drawing in screen space.</param>
    /// <param name="normalMap">
    /// A normal map laid out exactly like the sprite's texture (same size and UVs), or null for a flat
    /// surface. Normal maps use the usual convention: green points up.
    /// </param>
    /// <param name="samplerState">Defaults to point sampling (crisp pixels).</param>
    public void BeginSprites(SpriteBatch spriteBatch, Matrix? view = null, Texture2D normalMap = null, SamplerState samplerState = null)
    {
        if (!_drawingLitGeometry)
        {
            // Lighting is off (see Enabled): there are no buffers to fill, so draw the sprites as they are.
            spriteBatch.Begin(samplerState: samplerState ?? SamplerState.PointClamp, transformMatrix: view);
            return;
        }

        var material = Core.DeferredSpriteMaterial;
        material.SetParameter("NormalMap", normalMap ?? Core.FlatNormalMap);

        // Set every time: reloading the shader resets it to the first technique.
        string technique = _pass switch
        {
            GeometryPass.Color => "DeferredSpriteColor",
            GeometryPass.Normal => "DeferredSpriteNormal",
            _ => "DeferredSprite"
        };
        material.Effect.CurrentTechnique = material.Effect.Techniques[technique];

        // Opaque: the two render targets must receive the exact values the shader wrote, not a blend of
        // them with what was there. The shader cuts out transparent pixels itself.
        // SpriteBatch only sets the sampler for the sprite's own texture (slot 0). The normal map is slot 1,
        // so give it the same crisp sampling here.
        Core.GraphicsDevice.SamplerStates[1] = samplerState ?? SamplerState.PointClamp;

        spriteBatch.Begin(
            samplerState: samplerState ?? SamplerState.PointClamp,
            blendState: BlendState.Opaque,
            effect: material.Effect,
            transformMatrix: view);
    }

    /// <summary>
    /// Draws one lit frame onto the current render target (the virtual screen, normally).
    /// </summary>
    /// <param name="view">The camera's view matrix (<c>Camera2D.GetViewMatrix()</c>), or null if lights and casters are in screen space.</param>
    /// <param name="drawGeometry">
    /// Draws the lit world; see <see cref="BeginSprites"/>. Where multiple render targets are not used
    /// (<see cref="DeferredRenderer.UseMultipleRenderTargets"/> is false, the default on mobile) it is called twice
    /// per frame, so it should only draw.
    /// </param>
    /// <param name="prepareStencil">Optional, see <see cref="DeferredRenderer.DrawLights"/>.</param>
    public void Render(Matrix? view, Action drawGeometry, Action<BlendState, DepthStencilState> prepareStencil = null)
    {
        if (drawGeometry == null) throw new ArgumentNullException(nameof(drawGeometry));

        if (!Enabled || LastError != null)
        {
            // Lighting off (or it failed on this device): draw the world straight to the screen, fully lit.
            drawGeometry();
            return;
        }

        try
        {
            RenderLit(view, drawGeometry, prepareStencil);
        }
        catch (Exception ex)
        {
            LastError = ex.ToString();
            Console.WriteLine("[Lighting] Lit frame failed, drawing unlit from now on: " + LastError);

            _drawingLitGeometry = false;
            _pass = GeometryPass.Both;

            // Put the graphics device back in a usable state: the right render target, and no half-finished batch.
            try { Renderer.Finish(); } catch { }
            try { Core.SpriteBatch.End(); } catch { }

            drawGeometry();
        }
    }

    private void RenderLit(Matrix? view, Action drawGeometry, Action<BlendState, DepthStencilState> prepareStencil)
    {
        Renderer.StartColorPhase();
        _drawingLitGeometry = true;
        try
        {
            if (Renderer.UseMultipleRenderTargets)
            {
                // One draw fills both buffers.
                _pass = GeometryPass.Both;
                drawGeometry();
            }
            else
            {
                // No multiple render targets (mobile): draw the world twice, so drawGeometry runs twice per frame
                // and must only draw, not change the game's state.
                _pass = GeometryPass.Color;
                drawGeometry();

                Renderer.StartNormalPhase();
                _pass = GeometryPass.Normal;
                drawGeometry();
            }
        }
        finally
        {
            _drawingLitGeometry = false;
            _pass = GeometryPass.Both;
        }
        Renderer.Finish();

        Renderer.DrawLights(Lights, ShadowsEnabled ? Casters : null, prepareStencil, view);
        Renderer.Finish();

        // The soft halo around objects' bases. Independent of the lights, so it also shows in the dark.
        Renderer.DrawContactShadows(ShadowsEnabled ? Casters : null, view);
        Renderer.Finish();

        Renderer.DrawComposite(AmbientColor, AmbientIntensity);
    }

    public void Dispose()
    {
        if (_ownsRenderer) Renderer.Dispose();
    }
}