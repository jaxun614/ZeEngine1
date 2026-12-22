// Draws lit sprites into two render targets at once:
//   COLOR0 -> color buffer:  the sprite's color (times the tint)
//   COLOR1 -> normal buffer: the sprite's normal map, looked up with the same texture coordinates
// Transparent pixels are cut out so they leave both buffers untouched.
//
// Writing two targets at once (multiple render targets) is not available on every mobile GPU, so there are
// two more techniques that write one target each: DeferredSpriteColor and DeferredSpriteNormal. On mobile the
// world is drawn twice, once with each. DeferredRenderer.UseMultipleRenderTargets picks which way is used.
// Only the pixel shader is replaced; SpriteBatch's own vertex shader stays.

#if OPENGL
	#define SV_POSITION POSITION
	#define PS_SHADERMODEL ps_3_0
#else
	#define PS_SHADERMODEL ps_4_0_level_9_1
#endif

Texture2D SpriteTexture;
sampler2D SpriteTextureSampler = sampler_state
{
	Texture = <SpriteTexture>;
};

Texture2D NormalMap;
sampler2D NormalMapSampler = sampler_state
{
	Texture = <NormalMap>;
};

struct VertexShaderOutput
{
	float4 Position : SV_POSITION;
	float4 Color : COLOR0;
	float2 TexCoord : TEXCOORD0;
};

struct PixelOutput
{
	float4 Color : COLOR0;
	float4 Normal : COLOR1;
};

PixelOutput MainPS(VertexShaderOutput input)
{
	float4 texel = tex2D(SpriteTextureSampler, input.TexCoord);
	clip(texel.a - 0.5);

	float4 normal = tex2D(NormalMapSampler, input.TexCoord);

	PixelOutput output;
	output.Color = float4((texel * input.Color).rgb, 1);
	output.Normal = float4(normal.rgb, 1);
	return output;
}

// One target only: the color buffer.
float4 ColorPS(VertexShaderOutput input) : COLOR
{
	float4 texel = tex2D(SpriteTextureSampler, input.TexCoord);
	clip(texel.a - 0.5);
	return float4((texel * input.Color).rgb, 1);
}

// One target only: the normal buffer. Cuts out the same pixels as ColorPS, so the two buffers line up.
float4 NormalPS(VertexShaderOutput input) : COLOR
{
	float4 texel = tex2D(SpriteTextureSampler, input.TexCoord);
	clip(texel.a - 0.5);
	return float4(tex2D(NormalMapSampler, input.TexCoord).rgb, 1);
}

technique DeferredSpriteColor
{
	pass P0
	{
		PixelShader = compile PS_SHADERMODEL ColorPS();
	}
}

technique DeferredSpriteNormal
{
	pass P0
	{
		PixelShader = compile PS_SHADERMODEL NormalPS();
	}
}

technique DeferredSprite
{
	pass P0
	{
		PixelShader = compile PS_SHADERMODEL MainPS();
	}
}
