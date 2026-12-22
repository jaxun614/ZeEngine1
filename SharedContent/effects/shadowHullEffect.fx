// Draws the shadow of one edge of a shadow caster into the stencil buffer (no color is written).
//
// DeferredRenderer draws every edge as a 1x1 pixel sprite. The sprite's position is the start of the edge
// (point A) and its vertex color carries the vector from A to B, packed into four bytes. The vertex shader
// turns the little sprite into a quad: the edge itself plus the same edge pushed away from the light.
// Everything that quad covers is in shadow.
//
// Only edges that face AWAY from the light are extruded, so the object stays lit on the side the light
// hits, and everything behind it goes dark.

#if OPENGL
	#define SV_POSITION POSITION
	#define VS_SHADERMODEL vs_3_0
	#define PS_SHADERMODEL ps_3_0
#else
	#define VS_SHADERMODEL vs_4_0_level_9_1
	#define PS_SHADERMODEL ps_4_0_level_9_1
#endif

float4x4 MatrixTransform;   // set by SpriteBatch

float2 ScreenSize;          // size of the buffers in pixels
float2 LightPosition;       // screen pixels (for soft shadows: one spot on the light's disc)
float  ShadowLength;        // how far a shadow reaches from its edge, in screen pixels
float  ShadowIntensity;     // 1 = solid shadow, below 1 = see-through (dithered)
float  ShadowFade;          // 0 = the shadow keeps its strength to the end, 0.5 = it fades over its last half

struct VertexShaderInput
{
	float4 Position : POSITION0;
	float4 Color    : COLOR0;
	float2 TexCoord : TEXCOORD0;
};

struct HullOutput
{
	float4 Position : SV_POSITION;
	float2 TextureCoordinates : TEXCOORD0;   // x: 0 at the edge, 1 at the far end of the shadow
	float2 PixelPosition : TEXCOORD1;        // screen pixels, for the dither pattern
};

// Bayer 4x4 threshold (0..15 over 16) worked out with arithmetic. Indexing a constant array with a computed
// index is not allowed in GLSL ES pixel shaders, which is what mobile GPUs run, so no array is used here.
// The 2x2 Bayer matrix is [0 2; 3 1], and the 4x4 one is 4 * M2(low bits) + M2(high bits).
float Bayer2(float2 c)
{
    return 2.0 * c.x + 3.0 * c.y - 4.0 * c.x * c.y;
}

float Bayer4(float2 cell)
{
    float2 low = fmod(cell, 2.0);
    float2 high = floor(cell * 0.5);
    return (4.0 * Bayer2(low) + Bayer2(high)) / 16.0;
}

float2 UnpackVector2FromColor_SNorm(float4 color)
{
    // Convert [0,1] to byte range [0,255]
    float4 bytes = color * 255.0;

    // Reconstruct 16-bit unsigned ints (x and y)
    float xInt = bytes.r * 256.0 + bytes.g;
    float yInt = bytes.b * 256.0 + bytes.a;

    // Convert from unsigned to signed short range [-32768, 32767]
    if (xInt >= 32768.0) xInt -= 65536.0;
    if (yInt >= 32768.0) yInt -= 65536.0;

    // Convert from signed 16-bit to float in [-1, 1]
    return float2(xInt, yInt) / 32767.0;
}

HullOutput ShadowHullVS(VertexShaderInput input)
{
    HullOutput output;

    // The sprite is 1x1 pixel, so its corner (TexCoord is 0 or 1) is the only thing added to the edge start.
    float2 corner = input.TexCoord;
    float2 A = input.Position.xy - corner;
    float2 aToB = UnpackVector2FromColor_SNorm(input.Color) * ScreenSize;
    float2 B = A + aToB;

    // Grow the edge by one pixel at both ends so neighbouring edges overlap and leave no cracks.
    float2 direction = normalize(aToB);
    A -= direction;
    B += direction;

    // The edge faces the light when the light is on the side its normal points away from; those are skipped.
    float2 normal = float2(-direction.y, direction.x);
    float facing = dot(normal, LightPosition - A);

    // Push both ends away from the light. When the light is close to a wide edge the two rays spread far
    // apart and the straight line between the far ends would cut back into the lit area, so the far ends
    // go a bit farther the wider the angle is.
    float2 rayA = normalize(A - LightPosition);
    float2 rayB = normalize(B - LightPosition);
    float cosHalfAngle = sqrt(saturate((1.0 + dot(rayA, rayB)) * 0.5));
    float extrude = ShadowLength / max(cosHalfAngle, 0.2);
    float2 a = A + extrude * rayA;
    float2 b = B + extrude * rayB;

    // Corner x picks the edge (0) or the far end (1); corner y picks the A side (0) or the B side (1).
    float2 nearPoint = lerp(A, B, corner.y);
    float2 farPoint = lerp(a, b, corner.y);
    float2 pos = lerp(nearPoint, farPoint, corner.x);

    // A face turned toward the light casts nothing: collapse its quad to a point so it is never drawn.
    if (facing < 0.0)
        pos = A;

    output.Position = mul(float4(pos, input.Position.z, input.Position.w), MatrixTransform);
    output.TextureCoordinates = corner;
    output.PixelPosition = pos;
    return output;
}

float4 MainPS(HullOutput input) : COLOR
{
    // How strong the shadow is here: solid, or fading out toward the far end.
    float strength = ShadowIntensity;
    if (ShadowFade > 0.0001)
        strength = min(strength, saturate((1.0 - input.TextureCoordinates.x) / ShadowFade));

    // Solid shadows skip the dither. Weaker ones keep a share of the pixels, in an ordered pattern.
    if (strength < 0.999)
    {
        float2 cell = fmod(abs(floor(input.PixelPosition)), 4.0);
        if (Bayer4(cell) >= strength)
            clip(-1);
    }

    return float4(0, 0, 0, 1);   // only the stencil matters
}

technique SpriteDrawing
{
	pass P0
	{
		VertexShader = compile VS_SHADERMODEL ShadowHullVS();
		PixelShader = compile PS_SHADERMODEL MainPS();
	}
};
