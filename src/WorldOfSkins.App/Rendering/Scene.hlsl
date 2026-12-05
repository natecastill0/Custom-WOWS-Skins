// Scene shaders: sky, ship (physically based), ocean with ship reflections, the backdrop and floor of the
// studio view, shadow depth, ambient occlusion, bloom, tone mapping.
#pragma pack_matrix(row_major)

cbuffer Frame : register(b0)
{
    float4x4 ViewProj;
    float4x4 InvViewProj;
    float4x4 LightViewProj;
    float4 CameraPos;   // xyz position, w time in seconds
    float4 SunDir;      // xyz direction toward the sun, w exposure
    float4 SunColor;    // rgb radiance
    float4 Hull;        // xy half length and half beam at the waterline in metres, z shadow texel size
    float4 Scene;       // x 1 for the studio view without the sea, y height of its floor, z 1 to draw the floor grid, w ship length
};

cbuffer Object : register(b1)
{
    float4x4 World;
    float4 BaseColor;   // rgb linear colour, a 1 to use the albedo map
    float4 Finish;      // x roughness, y metallic, z 1 to tint the part as selected or 2 as marked, w 1 for the base colour without light
    float4 Flags;       // x 1 with a normal map, y 1 with a metallic-roughness map, z alpha cutoff, w 1 when blended
};
// The screen passes reuse Flags: blur direction in xy; occlusion scale and radius in xy; occlusion and bloom strength in xy.

Texture2D AlbedoMap : register(t0);
Texture2D ShadowMap : register(t1);
Texture2D WaveMap : register(t2);
Texture2D HdrMap : register(t3);
Texture2D NormalMap : register(t4);
Texture2D MetalRoughMap : register(t5);
Texture2D ReflectMap : register(t6);
Texture2D BloomMap : register(t7);
Texture2DMS<float> DepthMap : register(t8);
Texture2D OcclusionMap : register(t9);
SamplerState WrapSampler : register(s0);
SamplerComparisonState ShadowSampler : register(s1);
SamplerState ClampSampler : register(s2);

static const float PI = 3.14159265;

// ---------------------------------------------------------------- noise

float Hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float Noise2(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = Hash21(i), b = Hash21(i + float2(1, 0)), c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float Fbm(float2 p)
{
    float sum = 0.0, amp = 0.5;
    for (int i = 0; i < 5; i++)
    {
        sum += amp * Noise2(p);
        p = p * 2.03 + 17.1;
        amp *= 0.5;
    }
    return sum;
}

// ---------------------------------------------------------------- sky

float3 Sky(float3 d, float clouds, float disc)
{
    float3 sun = SunDir.xyz;
    float up = max(d.y, 0.0);
    float3 zenith = float3(0.10, 0.26, 0.62);
    float3 horizon = float3(0.62, 0.74, 0.88);
    float3 color = lerp(zenith, horizon, pow(1.0 - up, 3.5));

    float cosSun = saturate(dot(d, sun));
    color += float3(1.0, 0.82, 0.60) * (0.22 * pow(cosSun, 6.0) + 0.9 * pow(cosSun, 96.0));
    color += disc * SunColor.rgb * 30.0 * smoothstep(0.99990, 0.99996, cosSun);

    if (clouds > 0.5)
    {
        float2 uv = d.xz / (up + 0.08) * 0.9 + CameraPos.w * 0.0025;
        float n = Fbm(uv);
        float cover = smoothstep(0.50, 0.78, n) * smoothstep(0.0, 0.10, d.y);
        float3 cloudColor = lerp(float3(0.62, 0.68, 0.78), float3(1.35, 1.30, 1.22), saturate(n * 1.6 - 0.55 + 0.35 * cosSun));
        color = lerp(color, cloudColor, cover * 0.9);
    }

    // Below the horizon the ray meets the sea.
    float below = saturate(-d.y / 0.08);
    return lerp(color, float3(0.03, 0.08, 0.12), below * below * (3.0 - 2.0 * below));
}

// Surroundings of the studio view: a soft box, light above and darker below, without colour of its own.
float3 StudioLight(float3 d)
{
    return lerp(float3(0.20, 0.21, 0.23), float3(0.92, 0.94, 0.98), smoothstep(-0.35, 0.85, d.y));
}

float3 Irradiance(float3 n)
{
    if (Scene.x > 0.5) return lerp(float3(0.30, 0.31, 0.33), float3(0.66, 0.68, 0.71), n.y * 0.5 + 0.5);
    float3 skyAverage = float3(0.36, 0.48, 0.66);
    float3 sea = float3(0.06, 0.11, 0.14) + SunColor.rgb * 0.02;
    return lerp(sea, skyAverage, n.y * 0.5 + 0.5);
}

float3 Fog(float3 color, float3 view, float dist)
{
    if (Scene.x > 0.5) return color;
    float amount = 1.0 - exp(-dist * 0.00015);
    float3 toward = normalize(float3(-view.x, 0.03, -view.z));
    return lerp(color, Sky(toward, 0.0, 0.0), amount);
}

// ---------------------------------------------------------------- lighting

float DistributionGgx(float noh, float a)
{
    float a2 = a * a;
    float d = noh * noh * (a2 - 1.0) + 1.0;
    return a2 / (PI * d * d + 1e-7);
}

float VisibilitySmith(float nov, float nol, float a)
{
    float k = a * 0.5;
    return 0.25 / ((nov * (1.0 - k) + k) * (nol * (1.0 - k) + k) + 1e-5);
}

float3 FresnelSchlick(float3 f0, float voh)
{
    return f0 + (1.0 - f0) * pow(1.0 - voh, 5.0);
}

float3 EnvironmentBrdf(float3 f0, float roughness, float nov)
{
    const float4 c0 = float4(-1.0, -0.0275, -0.572, 0.022);
    const float4 c1 = float4(1.0, 0.0425, 1.04, -0.04);
    float4 r = roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * nov)) * r.x + r.y;
    float2 ab = float2(-1.04, 1.04) * a004 + r.zw;
    return f0 * ab.x + ab.y;
}

float Shadow(float4 lightPos, float bias)
{
    float3 p = lightPos.xyz / lightPos.w;
    float2 uv = p.xy * float2(0.5, -0.5) + 0.5;
    float sum = 0.0;
    for (int y = -2; y <= 2; y++)
    {
        for (int x = -2; x <= 2; x++)
        {
            sum += ShadowMap.SampleCmpLevelZero(ShadowSampler, uv + float2(x, y) * Hull.z, p.z - bias);
        }
    }
    float2 edge = abs(uv - 0.5);
    float inside = step(max(edge.x, edge.y), 0.5) * step(p.z, 1.0);
    return lerp(1.0, sum / 25.0, inside);
}

// ---------------------------------------------------------------- sky and tone mapping passes

struct ScreenVS
{
    float4 pos : SV_Position;
    float2 ndc : TEXCOORD0;
};

ScreenVS ScreenVertex(uint id : SV_VertexID)
{
    ScreenVS o;
    float2 uv = float2((id << 1) & 2, id & 2);
    o.ndc = uv * 2.0 - 1.0;
    o.pos = float4(o.ndc, 1.0, 1.0);
    return o;
}

float4 SkyPixel(ScreenVS i) : SV_Target
{
    if (Scene.x > 0.5)
    {
        // Backdrop of the studio view: a vertical gradient, a little lighter behind the ship.
        float t = i.ndc.y * 0.5 + 0.5;
        float3 backdrop = lerp(float3(0.017, 0.021, 0.028), float3(0.043, 0.055, 0.079), smoothstep(0.0, 1.0, t));
        backdrop += float3(0.020, 0.024, 0.030) * saturate(1.0 - length(i.ndc * float2(0.75, 1.1)));
        return float4(backdrop, 1.0);
    }
    float4 farPoint = mul(float4(i.ndc, 1.0, 1.0), InvViewProj);
    float3 d = normalize(farPoint.xyz / farPoint.w - CameraPos.xyz);
    return float4(Sky(d, 1.0, 1.0), 1.0);
}

float3 Aces(float3 x)
{
    return saturate(x * (2.51 * x + 0.03) / (x * (2.43 * x + 0.59) + 0.14));
}

float2 ScreenUv(ScreenVS i)
{
    return i.ndc * float2(0.5, -0.5) + 0.5;
}

float4 TonePixel(ScreenVS i) : SV_Target
{
    float3 color = HdrMap.Load(int3(i.pos.xy, 0)).rgb;
    color *= lerp(1.0, OcclusionMap.Load(int3(i.pos.xy, 0)).r, Flags.x);
    color += BloomMap.SampleLevel(ClampSampler, ScreenUv(i), 0).rgb * Flags.y;
    color *= SunDir.w;
    float vignette = 1.0 - 0.18 * dot(i.ndc, i.ndc) * 0.5;
    color = Aces(color * vignette);
    color = pow(color, 1.0 / 2.2);
    color += (Hash21(i.pos.xy) - 0.5) / 255.0;
    return float4(color, 1.0);
}

// ---------------------------------------------------------------- bloom

// Keeps what is brighter than white and reduces the frame to a quarter of its size.
float4 BrightPixel(ScreenVS i) : SV_Target
{
    uint width, height;
    HdrMap.GetDimensions(width, height);
    float2 size = float2(width, height);
    float2 uv = ScreenUv(i);
    float3 total = float3(0.0, 0.0, 0.0);
    float weight = 0.0;
    for (int k = 0; k < 4; k++)
    {
        float2 corner = float2(k & 1, k >> 1) * 2.0 - 1.0;
        float3 c = HdrMap.SampleLevel(ClampSampler, uv + corner / size, 0).rgb;
        // Weighting by brightness keeps single glints from flickering.
        float w = 1.0 / (1.0 + max(c.r, max(c.g, c.b)));
        total += c * w;
        weight += w;
    }
    float3 color = total / weight;
    float peak = max(color.r, max(color.g, color.b));
    return float4(color * (max(peak - 1.4, 0.0) / max(peak, 1e-4)), 1.0);
}

static const float BlurWeights[5] = { 0.2270270, 0.1945946, 0.1216216, 0.0540541, 0.0162162 };

float4 BlurPixel(ScreenVS i) : SV_Target
{
    uint width, height;
    BloomMap.GetDimensions(width, height);
    float2 size = float2(width, height);
    float2 uv = ScreenUv(i);
    float2 hop = Flags.xy * 1.5 / size;
    float3 total = BloomMap.SampleLevel(ClampSampler, uv, 0).rgb * BlurWeights[0];
    for (int k = 1; k < 5; k++)
    {
        total += BloomMap.SampleLevel(ClampSampler, uv + hop * k, 0).rgb * BlurWeights[k];
        total += BloomMap.SampleLevel(ClampSampler, uv - hop * k, 0).rgb * BlurWeights[k];
    }
    return float4(total, 1.0);
}

// ---------------------------------------------------------------- ambient occlusion

float3 WorldAt(int2 px, float2 size)
{
    float depth = DepthMap.Load(px, 0);
    float2 ndc = (float2(px) + 0.5) / size * float2(2.0, -2.0) + float2(-1.0, 1.0);
    float4 world = mul(float4(ndc, depth, 1.0), InvViewProj);
    return world.xyz / world.w;
}

// Occlusion from the depth buffer: red holds the open fraction, green the distance to the camera.
float4 OcclusionPixel(ScreenVS i) : SV_Target
{
    uint width, height, count;
    DepthMap.GetDimensions(width, height, count);
    float2 size = float2(width, height);
    int2 px = int2(i.pos.xy);
    if (DepthMap.Load(px, 0) >= 1.0) return float4(1.0, 60000.0, 0.0, 1.0);

    float3 p = WorldAt(px, size);
    float dist = length(p - CameraPos.xyz);
    float reach = Flags.y;
    float pixels = Flags.x * reach / dist;
    if (pixels < 1.5) return float4(1.0, dist, 0.0, 1.0);
    pixels = min(pixels, 48.0);

    // Normal from the nearer neighbour on each axis, so edges do not bend it.
    float3 ax = WorldAt(px + int2(1, 0), size) - p, cx = p - WorldAt(px - int2(1, 0), size);
    float3 ay = WorldAt(px + int2(0, 1), size) - p, cy = p - WorldAt(px - int2(0, 1), size);
    float3 dx = dot(ax, ax) < dot(cx, cx) ? ax : cx;
    float3 dy = dot(ay, ay) < dot(cy, cy) ? ay : cy;
    float3 n = normalize(cross(dx, dy));
    n = dot(n, CameraPos.xyz - p) < 0.0 ? -n : n;

    // The rotation repeats every four pixels; the blur pass averages one full period.
    int cell = (px.x & 3) + ((px.y & 3) << 2);
    float jitter = ((cell * 7) & 15) / 16.0;
    float total = 0.0;
    for (int k = 0; k < 12; k++)
    {
        float turn = (k + jitter) * 2.39996;
        float spread = sqrt((k + 0.5) / 12.0) * pixels;
        int2 at = px + int2(round(float2(cos(turn), sin(turn)) * spread));
        float3 d = (WorldAt(at, size) - p) / reach;
        total += max(dot(d, n) - 0.03, 0.0) / (dot(d, d) + 0.02);
    }
    return float4(saturate(1.0 - total * (0.76 / 12.0)), dist, 0.0, 1.0);
}

float4 OcclusionBlurPixel(ScreenVS i) : SV_Target
{
    int2 px = int2(i.pos.xy);
    float2 mid = OcclusionMap.Load(int3(px, 0)).rg;
    float total = 0.0, weight = 0.0;
    for (int y = -2; y < 2; y++)
    {
        for (int x = -2; x < 2; x++)
        {
            float2 tap = OcclusionMap.Load(int3(px + int2(x, y), 0)).rg;
            float w = abs(tap.g - mid.g) < 0.02 * mid.g + 0.3 ? 1.0 : 0.0;
            total += tap.r * w;
            weight += w;
        }
    }
    return float4(weight > 0.0 ? total / weight : mid.r, mid.g, 0.0, 1.0);
}

// ---------------------------------------------------------------- ship

struct ShipIn
{
    float3 pos : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
};

struct ShipVS
{
    float4 pos : SV_Position;
    float3 world : TEXCOORD0;
    float3 normal : TEXCOORD1;
    float2 uv : TEXCOORD2;
    float4 light : TEXCOORD3;
};

ShipVS ShipVertex(ShipIn i)
{
    ShipVS o;
    float4 world = mul(float4(i.pos, 1.0), World);
    o.world = world.xyz;
    o.pos = mul(world, ViewProj);
    o.normal = mul(float4(i.normal, 0.0), World).xyz;
    o.uv = i.uv;
    o.light = mul(world, LightViewProj);
    return o;
}

float4 ShadowVertex(ShipIn i) : SV_Position
{
    return mul(mul(float4(i.pos, 1.0), World), LightViewProj);
}

void ShadowPixel()
{
}

float4 ShadeShip(ShipVS i, float3 camera)
{
    float4 texel = AlbedoMap.Sample(WrapSampler, i.uv);
    float3 sampled = texel.rgb;
    float3 tangentNormal = NormalMap.Sample(WrapSampler, i.uv).xyz * 2.0 - 1.0;
    float3 metalRough = MetalRoughMap.Sample(WrapSampler, i.uv).rgb;
    float3 dp1 = ddx(i.world), dp2 = ddy(i.world);
    float2 duv1 = ddx(i.uv), duv2 = ddy(i.uv);
    clip(lerp(1.0, texel.a, BaseColor.a) - Flags.z);
    float3 toCamera = camera - i.world;
    float dist = length(toCamera);
    float3 v = toCamera / dist;

    // Meshes are not guaranteed to have consistent winding: orient the normal toward the viewer.
    float3 face = normalize(cross(ddx(i.world), ddy(i.world)));
    face = dot(face, v) < 0.0 ? -face : face;
    float3 n = normalize(i.normal);
    n = dot(n, face) < 0.0 ? -n : n;

    // Tangent frame from screen-space derivatives, so models need no tangents.
    float3 dp2perp = cross(dp2, n), dp1perp = cross(n, dp1);
    float3 tangent = dp2perp * duv1.x + dp1perp * duv2.x;
    float3 bitangent = dp2perp * duv1.y + dp1perp * duv2.y;
    float frameScale = rsqrt(max(max(dot(tangent, tangent), dot(bitangent, bitangent)), 1e-20));
    // glTF normal maps point +Y up the image while texture coordinates run down it.
    float3 mapped = tangent * (frameScale * tangentNormal.x) - bitangent * (frameScale * tangentNormal.y) + n * tangentNormal.z;
    n = Flags.x > 0.5 && dot(mapped, mapped) > 1e-8 ? normalize(mapped) : n;

    float3 albedo = lerp(BaseColor.rgb, sampled, BaseColor.a);
    float roughness = Flags.y > 0.5 ? Finish.x * metalRough.g : Finish.x;
    float metallic = Flags.y > 0.5 ? Finish.y * metalRough.b : Finish.y;
    roughness = clamp(roughness, 0.06, 1.0);

    // Wet band above the waterline.
    float wet = (1.0 - smoothstep(0.2, 2.4, i.world.y + 0.9 * Noise2(i.world.xz * 0.3))) * (1.0 - Scene.x);
    albedo *= lerp(1.0, 0.6, wet);
    roughness = lerp(roughness, 0.16, wet);

    float3 l = SunDir.xyz;
    float3 h = normalize(l + v);
    float nol = saturate(dot(n, l));
    float nov = saturate(dot(n, v)) + 1e-4;
    float noh = saturate(dot(n, h));
    float voh = saturate(dot(v, h));

    float3 f0 = lerp(float3(0.04, 0.04, 0.04), albedo, metallic);
    float3 diffuse = albedo * (1.0 - metallic);
    float a = max(roughness * roughness, 0.002);

    float shadow = Shadow(i.light, 0.0012 + 0.004 * (1.0 - saturate(dot(face, l))));
    float3 specular = DistributionGgx(noh, a) * VisibilitySmith(nov, nol, a) * FresnelSchlick(f0, voh);
    float3 color = (diffuse / PI + specular) * SunColor.rgb * nol * shadow;

    // Sky light, darker in the lee of the sun where the ship shades itself.
    float occlusion = lerp(0.72, 1.0, shadow) * lerp(0.75, 1.0, saturate(i.world.y / 6.0));
    // Out of the water the whole hull is lit evenly.
    occlusion = lerp(occlusion, lerp(0.86, 1.0, shadow), Scene.x);
    float3 ambient = Irradiance(n);
    float3 r = reflect(-v, n);
    float3 surroundings = Scene.x > 0.5 ? StudioLight(r) : Sky(r, 0.0, 0.0);
    float3 environment = lerp(surroundings, ambient, saturate(roughness * 1.15));
    float horizonFade = saturate(1.0 + dot(r, face));
    color += (diffuse * ambient + environment * EnvironmentBrdf(f0, roughness, nov) * horizonFade) * occlusion;

    float alpha = Flags.w > 0.5 ? lerp(1.0, texel.a, BaseColor.a) : 1.0;
    // The mesh selected in the mesh list: a blue tint, stronger toward its outline, and never fully see-through.
    float rim = saturate(1.0 - nov);
    rim *= rim;
    float tint = 0.42 + 0.40 * rim;
    // The lines of the wireframe view keep one colour from every side. A line has no surface for the light, so
    // its shaded colour is dropped whatever it holds.
    if (Finish.w > 0.5)
    {
        color = BaseColor.rgb;
        tint = 0.85;
        alpha = 1.0;
    }
    // A marked part, such as one a part file adds, takes an amber tint in place of the blue one.
    float tinted = saturate(Finish.z);
    float3 tintColor = Finish.z > 1.5 ? float3(1.10, 0.52, 0.06) : float3(0.10, 0.50, 1.10);
    color = lerp(color, tintColor, tinted * tint);
    alpha = max(alpha, tinted * 0.6);
    return float4(Fog(color, v, dist), alpha);
}

float4 ShipPixel(ShipVS i) : SV_Target
{
    return ShadeShip(i, CameraPos.xyz);
}

// The ship mirrored in the plane of the sea, drawn as the water surface would show it.
ShipVS ReflectVertex(ShipIn i)
{
    ShipVS o = ShipVertex(i);
    o.pos = mul(float4(o.world.x, -o.world.y, o.world.z, 1.0), ViewProj);
    return o;
}

float4 ReflectPixel(ShipVS i) : SV_Target
{
    clip(i.world.y);
    return ShadeShip(i, CameraPos.xyz * float3(1.0, -1.0, 1.0));
}

// ---------------------------------------------------------------- studio floor

struct FloorVS
{
    float4 pos : SV_Position;
    float3 world : TEXCOORD0;
    float4 light : TEXCOORD1;
};

// The disc of the ocean, flat, at the height of the keel.
FloorVS FloorVertex(float3 position : POSITION)
{
    FloorVS o;
    float3 world = float3(position.x, Scene.y, position.z);
    o.world = world;
    o.pos = mul(float4(world, 1.0), ViewProj);
    o.light = mul(float4(world, 1.0), LightViewProj);
    return o;
}

float GridLine(float2 p, float cell, float thickness)
{
    float2 cellPos = p / cell;
    float2 perPixel = max(fwidth(cellPos), float2(1e-5, 1e-5));
    float2 toLine = abs(frac(cellPos - 0.5) - 0.5) / perPixel;
    // Each direction fades out on its own before its lines run together.
    float2 drawn = (1.0 - saturate(toLine - thickness)) * saturate(1.0 - perPixel * 3.0);
    return max(drawn.x, drawn.y);
}

// A faint pool of light below the ship that carries its shadow, and an optional grid of 10 and 50 metre
// cells, blended over the backdrop.
float4 FloorPixel(FloorVS i) : SV_Target
{
    float reach = max(Scene.w, 40.0);
    float dist = length(i.world.xz);
    float fade = 1.0 - smoothstep(reach * 0.55, reach * 1.35, dist);
    // Seen from the side the floor shrinks to a line: fade it out there.
    float3 toCamera = normalize(CameraPos.xyz - i.world);
    float facing = saturate(toCamera.y * 5.0);

    float sunShadow = 1.0 - Shadow(i.light, 0.002);
    // Soft contact shadow below the hull, from the waterline ellipse.
    float contact = 1.0 - smoothstep(0.55, 1.45, length(i.world.xz / max(Hull.xy, float2(1.0, 1.0))));
    float shade = saturate(sunShadow * 0.8 + contact * 0.45);

    float pool = (1.0 - smoothstep(reach * 0.10, reach * 1.05, dist)) * 0.13 * facing;
    float lit = pool * (1.0 - shade);
    float dark = shade * 0.5 * fade * facing;
    float grid = saturate(GridLine(i.world.xz, 10.0, 0.25) * 0.05 + GridLine(i.world.xz, 50.0, 0.4) * 0.10)
        * fade * facing * Scene.z;

    float alpha = saturate(lit + dark + grid);
    float3 color = (float3(0.36, 0.41, 0.48) * lit + float3(0.34, 0.40, 0.48) * grid) / max(alpha, 1e-4);
    return float4(color, alpha);
}

// ---------------------------------------------------------------- ocean

static const int SwellCount = 6;
static const float4 SwellSet[6] =
{
    // direction x, direction z, wavelength in metres, amplitude in metres
    float4(0.92, 0.39, 71.0, 0.24),
    float4(0.71, 0.70, 43.0, 0.15),
    float4(0.98, -0.17, 29.0, 0.10),
    float4(0.50, 0.87, 19.0, 0.065),
    float4(0.87, 0.50, 13.0, 0.045),
    float4(0.26, 0.97, 9.0, 0.03),
};

void Swell(float2 p, float t, float fade, out float3 offset, out float2 slope)
{
    offset = float3(0.0, 0.0, 0.0);
    slope = float2(0.0, 0.0);
    for (int i = 0; i < SwellCount; i++)
    {
        float2 dir = normalize(SwellSet[i].xy);
        float k = 6.2831853 / SwellSet[i].z;
        float amp = SwellSet[i].w * fade;
        float phase = k * dot(dir, p) - sqrt(9.81 * k) * t;
        float s = sin(phase), c = cos(phase);
        offset.y += amp * s;
        offset.xz += dir * (amp * 0.8 * c);
        slope += dir * (k * amp * c);
    }
}

struct WaterVS
{
    float4 pos : SV_Position;
    float3 world : TEXCOORD0;
    float2 base : TEXCOORD1;
    float4 light : TEXCOORD2;
    float height : TEXCOORD3;
};

WaterVS WaterVertex(float3 position : POSITION)
{
    WaterVS o;
    float2 base = position.xz;
    float fade = saturate(1.0 - length(base - CameraPos.xz) / 3000.0);
    float3 offset;
    float2 slope;
    Swell(base, CameraPos.w, fade, offset, slope);
    float3 world = float3(base.x, 0.0, base.y) + offset;
    o.world = world;
    o.base = base;
    o.height = offset.y;
    o.pos = mul(float4(world, 1.0), ViewProj);
    o.light = mul(float4(world, 1.0), LightViewProj);
    return o;
}

// Looks up the mirrored ship where a ray leaving the surface along r would meet it after the given length.
float4 ShipReflection(float3 p, float3 r, float reach)
{
    float3 q = p + r * reach;
    float4 projected = mul(float4(q.x, -q.y, q.z, 1.0), ViewProj);
    float2 uv = projected.xy / max(projected.w, 1e-4) * float2(0.5, -0.5) + 0.5;
    float2 edge = abs(uv - 0.5);
    return ReflectMap.SampleLevel(ClampSampler, uv, 0) * step(max(edge.x, edge.y), 0.5) * step(0.0, projected.w);
}

float4 WaterPixel(WaterVS i) : SV_Target
{
    float t = CameraPos.w;
    float2 detail = (WaveMap.Sample(WrapSampler, i.base / 41.0 + t * float2(0.011, 0.006)).rg * 2.0 - 1.0) * 1.0;
    detail += (WaveMap.Sample(WrapSampler, i.base / 12.7 + t * float2(-0.019, 0.023)).rg * 2.0 - 1.0) * 0.75;
    detail += (WaveMap.Sample(WrapSampler, i.base.yx / 3.9 + t * float2(0.037, -0.031)).rg * 2.0 - 1.0) * 0.5;

    float3 toCamera = CameraPos.xyz - i.world;
    float dist = length(toCamera);
    float3 v = toCamera / dist;

    float3 offset;
    float2 slope;
    Swell(i.base, t, exp(-dist / 2500.0), offset, slope);
    slope += detail * 0.20;
    float3 n = normalize(float3(-slope.x, 1.0, -slope.y));
    n = normalize(lerp(n, float3(0.0, 1.0, 0.0), 0.8 * saturate(dist / 9000.0)));

    float3 l = SunDir.xyz;
    float nov = saturate(dot(n, v)) + 0.02;
    float fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(n, v)), 5.0);

    float3 r = reflect(-v, n);
    r.y = abs(r.y) + 0.01;
    float3 reflection = Sky(normalize(r), 1.0, 0.0);

    // Ship reflection, from a calmer normal so the image holds together. It is stored premultiplied.
    float3 calm = normalize(lerp(float3(0.0, 1.0, 0.0), n, 0.45));
    float3 rs = reflect(-v, calm);
    rs.y = abs(rs.y) + 0.01;
    float4 mirrored = 0.5 * (ShipReflection(i.world, rs, 6.0) + ShipReflection(i.world, rs, 18.0));
    reflection = reflection * (1.0 - mirrored.a) + mirrored.rgb;

    float shadow = Shadow(i.light, 0.002);

    // Sun glitter.
    float3 h = normalize(l + v);
    float roughness = lerp(0.07, 0.30, saturate(dist / 3000.0));
    float a = roughness * roughness;
    float nol = saturate(dot(n, l));
    float glitter = DistributionGgx(saturate(dot(n, h)), a) * VisibilitySmith(nov, nol, a)
        * (0.02 + 0.98 * pow(1.0 - saturate(dot(v, h)), 5.0));
    float3 sun = min(SunColor.rgb * glitter * nol, float3(40.0, 40.0, 40.0)) * shadow;

    // Light scattered back out of the water body, brighter in the crests.
    float3 deep = float3(0.004, 0.034, 0.064);
    float3 crest = float3(0.012, 0.150, 0.170);
    float lift = saturate(i.height * 1.4 + 0.35 + 0.6 * detail.x * detail.y);
    float3 body = lerp(deep, crest, saturate(0.30 * lift + 0.25 * (1.0 - nov) * (1.0 - nov)));
    body *= (0.55 + 0.45 * shadow) * (0.35 + 0.65 * saturate(l.y * 1.6)) * 1.6;

    float3 color = lerp(body, reflection * (0.80 + 0.20 * shadow), fresnel) + sun;

    // Foam where the hull meets the water. Hull.xy describes the waterline as an ellipse.
    float2 q = i.world.xz;
    float k0 = length(q / Hull.xy);
    float k1 = length(q / (Hull.xy * Hull.xy));
    float gap = k0 * (k0 - 1.0) / max(k1, 1e-5);
    float foamNoise = Fbm(q * 0.55 + t * float2(0.11, 0.07)) * 0.6 + Noise2(q * 2.3 - t * 0.35) * 0.4;
    float foam = saturate(smoothstep(5.0, 0.0, gap) * 1.5 - foamNoise * 1.25);
    float3 foamColor = float3(0.82, 0.88, 0.90) * (Irradiance(float3(0.0, 1.0, 0.0)) + SunColor.rgb * 0.22 * nol * shadow);
    color = lerp(color, foamColor, foam * 0.75);

    return float4(Fog(color, v, dist), 1.0);
}
