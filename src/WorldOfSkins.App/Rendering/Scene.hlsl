// Scene shaders: sky, ship (physically based), ocean, shadow depth, tone mapping.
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
};

cbuffer Object : register(b1)
{
    float4x4 World;
    float4 BaseColor;   // rgb linear colour, a 1 to use the albedo map
    float4 Finish;      // x roughness, y metallic
    float4 Flags;       // x 1 with a normal map, y 1 with a metallic-roughness map, z alpha cutoff, w 1 when blended
};

Texture2D AlbedoMap : register(t0);
Texture2D ShadowMap : register(t1);
Texture2D WaveMap : register(t2);
Texture2D HdrMap : register(t3);
Texture2D NormalMap : register(t4);
Texture2D MetalRoughMap : register(t5);
SamplerState WrapSampler : register(s0);
SamplerComparisonState ShadowSampler : register(s1);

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

float3 Irradiance(float3 n)
{
    float3 skyAverage = float3(0.36, 0.48, 0.66);
    float3 sea = float3(0.06, 0.11, 0.14) + SunColor.rgb * 0.02;
    return lerp(sea, skyAverage, n.y * 0.5 + 0.5);
}

float3 Fog(float3 color, float3 view, float dist)
{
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
    float4 farPoint = mul(float4(i.ndc, 1.0, 1.0), InvViewProj);
    float3 d = normalize(farPoint.xyz / farPoint.w - CameraPos.xyz);
    return float4(Sky(d, 1.0, 1.0), 1.0);
}

float3 Aces(float3 x)
{
    return saturate(x * (2.51 * x + 0.03) / (x * (2.43 * x + 0.59) + 0.14));
}

float4 TonePixel(ScreenVS i) : SV_Target
{
    float3 color = HdrMap.Load(int3(i.pos.xy, 0)).rgb * SunDir.w;
    float vignette = 1.0 - 0.18 * dot(i.ndc, i.ndc) * 0.5;
    color = Aces(color * vignette);
    color = pow(color, 1.0 / 2.2);
    color += (Hash21(i.pos.xy) - 0.5) / 255.0;
    return float4(color, 1.0);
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

float4 ShipPixel(ShipVS i) : SV_Target
{
    float4 texel = AlbedoMap.Sample(WrapSampler, i.uv);
    float3 sampled = texel.rgb;
    float3 tangentNormal = NormalMap.Sample(WrapSampler, i.uv).xyz * 2.0 - 1.0;
    float3 metalRough = MetalRoughMap.Sample(WrapSampler, i.uv).rgb;
    float3 dp1 = ddx(i.world), dp2 = ddy(i.world);
    float2 duv1 = ddx(i.uv), duv2 = ddy(i.uv);
    clip(lerp(1.0, texel.a, BaseColor.a) - Flags.z);
    float3 toCamera = CameraPos.xyz - i.world;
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
    float wet = 1.0 - smoothstep(0.2, 2.4, i.world.y + 0.9 * Noise2(i.world.xz * 0.3));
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
    float3 ambient = Irradiance(n);
    float3 r = reflect(-v, n);
    float3 environment = lerp(Sky(r, 0.0, 0.0), ambient, saturate(roughness * 1.15));
    float horizonFade = saturate(1.0 + dot(r, face));
    color += (diffuse * ambient + environment * EnvironmentBrdf(f0, roughness, nov) * horizonFade) * occlusion;

    float alpha = Flags.w > 0.5 ? lerp(1.0, texel.a, BaseColor.a) : 1.0;
    return float4(Fog(color, v, dist), alpha);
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
