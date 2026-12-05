// Draws one light (round or cone) into the light buffer.
//
// The sprite being drawn is the NORMAL BUFFER, cut to the light's rectangle with a matching source
// rectangle, so TexCoord is a position on the screen and the sprite texture holds each pixel's normal.
// Blend state is additive; the stencil test (set up in DeferredRenderer) removes shadowed pixels.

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

float2 ScreenSize;      // size of the buffers in pixels
float2 LightPosition;   // screen pixels
float  LightRadius;     // screen pixels
float  LightIntensity;
float  LightHeight;     // how far the light floats above the surface, in screen pixels
float2 ConeDirection;   // unit vector on the screen; only used when ConeCosOuter > -1.5
float  ConeCosOuter;    // cosine of half the cone angle; below -1.5 means "no cone"
float  ConeCosInner;    // cosine of the angle where the fade begins

struct VertexShaderOutput
{
	float4 Position : SV_POSITION;
	float4 Color : COLOR0;
	float2 TexCoord : TEXCOORD0;
};

float4 MainPS(VertexShaderOutput input) : COLOR
{
	float4 packedNormal = tex2D(SpriteTextureSampler, input.TexCoord);

	// Nothing was drawn here (alpha 0): leave it dark.
	if (packedNormal.a < 0.5)
		return float4(0, 0, 0, 1);

	// Normal maps keep green pointing up, the screen has y pointing down.
	float3 normal = normalize(packedNormal.xyz * 2.0 - 1.0);

	float2 pixel = input.TexCoord * ScreenSize;
	float2 toLight = LightPosition - pixel;
	float dist = length(toLight);

	// Smooth falloff that reaches exactly 0 at the radius.
	float falloff = saturate(1.0 - dist / LightRadius);
	falloff *= falloff;

	float3 lightDir = normalize(float3(toLight.x, -toLight.y, LightHeight));
	float diffuse = saturate(dot(normal, lightDir));

	float cone = 1.0;
	if (ConeCosOuter > -1.5)
	{
		float2 fromLight = -toLight / max(dist, 0.0001);
		cone = smoothstep(ConeCosOuter, ConeCosInner, dot(fromLight, ConeDirection));
	}

	float3 light = input.Color.rgb * (LightIntensity * falloff * diffuse * cone);
	return float4(light, 1);
}

technique PointLight
{
	pass P0
	{
		PixelShader = compile PS_SHADERMODEL MainPS();
	}
}
