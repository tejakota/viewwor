namespace Viewwor;

/// <summary>
/// One lighting shader drives the whole game: sun + hemisphere ambient + up to 8 point lights,
/// distance fog, contact darkening, and a handful of procedural "surfaces" (concrete, grass, tiles,
/// brick, corrugated metal, lit city windows...) so the arenas get texture without any image files.
/// </summary>
public static class Shaders
{
    public const string Vs = @"#version 330
in vec3 vertexPosition;
in vec3 vertexNormal;
in vec4 vertexColor;
in vec2 vertexTexCoord;
in vec4 vertexTangent;      // characters: the vertex on the unposed body (xyz, metres) and its material class (w)
uniform mat4 mvp;
uniform mat4 matModel;
uniform mat4 matNormal;
out vec3 fragPos;
out vec3 fragNormal;
out vec4 fragColor;
out vec2 fragUV;
out vec4 fragBind;
void main()
{
    fragColor = vertexColor;
    fragUV = vertexTexCoord;
    fragBind = vertexTangent;
    fragPos = vec3(matModel * vec4(vertexPosition, 1.0));
    fragNormal = normalize(vec3(matNormal * vec4(vertexNormal, 0.0)));
    gl_Position = mvp * vec4(vertexPosition, 1.0);
}";

    public const string DepthVs = @"#version 330
in vec3 vertexPosition;
uniform mat4 mvp;
void main() { gl_Position = mvp * vec4(vertexPosition, 1.0); }";

    public const string DepthFs = @"#version 330
out vec4 finalColor;
void main() { finalColor = vec4(1.0); }";

    public const string Fs = @"#version 330
in vec3 fragPos;
in vec3 fragNormal;
in vec4 fragColor;
in vec2 fragUV;
in vec4 fragBind;
uniform vec4 colDiffuse;
uniform vec3 viewPos;
uniform vec3 sunDir;
uniform vec3 sunColor;
uniform vec3 ambSky;
uniform vec3 ambGround;
uniform vec3 fogColor;
uniform float fogDensity;
uniform vec4 lightPos[8];
uniform vec4 lightCol[8];
uniform int lightCount;
uniform int surface;
uniform float flash;
uniform mat4 lightVP;
uniform sampler2D shadowMap;
uniform int shadowOn;
// real materials (ambientCG): colour and normal map of the current surface, sampled in world space
uniform sampler2D texAlb;
uniform sampler2D texNrm;
uniform int texOn;          // 1: the surface has a material bound
uniform float texScale;     // metres per repeat of the texture
uniform vec3 texAvg;        // the material's average colour (the texture is rescaled to average to the surface's own colour)
uniform sampler2D texture0; // a model's own colour texture (surface 13)
// characters (surface 16): clothing weaves, mapped on the unposed body so they move with it
uniform int charOn;
uniform sampler2D charCotton;
uniform sampler2D charCottonN;
uniform sampler2D charTwill;
uniform sampler2D charTwillN;
uniform sampler2D charLeather;
uniform sampler2D charCheck;
uniform vec3 charAvg;       // average brightness of cotton, twill, leather
uniform vec3 charCheckAvg;  // average colour of the checked cloth
out vec4 finalColor;

float shadowFactor(vec3 n, vec3 L)
{
    if (shadowOn == 0) return 1.0;
    vec4 lp = lightVP * vec4(fragPos, 1.0);
    vec3 pc = lp.xyz / lp.w * 0.5 + 0.5;
    if (pc.x < 0.0 || pc.x > 1.0 || pc.y < 0.0 || pc.y > 1.0 || pc.z > 1.0) return 1.0;
    float bias = max(0.0016 * (1.0 - dot(n, L)), 0.00045);
    vec2 texel = 1.0 / vec2(textureSize(shadowMap, 0));
    float lit = 0.0;
#ifdef GL_ES
    // phones: a 2x2 kernel (4 lookups a pixel instead of 9) - nearly the same soft edge at well under half the cost
    for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
        {
            float d = texture(shadowMap, pc.xy + (vec2(x, y) - 0.5) * texel * 1.6).r;
            lit += (pc.z - bias > d) ? 0.0 : 1.0;
        }
    return lit / 4.0;
#else
    for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        {
            float d = texture(shadowMap, pc.xy + vec2(x, y) * texel * 1.2).r;
            lit += (pc.z - bias > d) ? 0.0 : 1.0;
        }
    return lit / 9.0;
#endif
}

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p)
{
    vec2 i = floor(p); vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}
vec2 wallUV(vec3 n) { return abs(n.x) > 0.5 ? fragPos.zy : fragPos.xy; }

void main()
{
    vec3 base = colDiffuse.rgb * fragColor.rgb;
    vec3 n = normalize(fragNormal);
    bool unlit = false;
    float wrap = 0.0, specAmt = 0.0, specPow = 16.0;
    bool aniso = false;

    if (surface == 16 && charOn == 1) {
        // what each part of a body is made of: 1 skin, 2 cotton, 3 trouser twill, 4 hair, 6 leather, 7 metal,
        // 8 checked cotton, 9 stubbled skin
        vec3 bp = fragBind.xyz;
        int cls = int(fragBind.w + 0.5);
        float ang = atan(bp.x, bp.z);
        vec2 cyl = vec2(ang * 0.17, bp.y);                    // metres round the body and up it
        vec3 tw = cross(vec3(0.0, 1.0, 0.0), n);
        tw = dot(tw, tw) > 1e-6 ? normalize(tw) : vec3(1.0, 0.0, 0.0);
        vec3 bw = cross(n, tw);
        // which way this bit of the unposed body faces: projecting the cloth along it (three ways, blended) keeps
        // the weave square on arms and shoulders, where a wrap round the trunk would stretch it into streaks
        vec3 bn = cross(dFdx(bp), dFdy(bp));
        bn = dot(bn, bn) > 1e-14 ? normalize(bn) : vec3(0.0, 0.0, 1.0);
        vec3 bwt = pow(abs(bn), vec3(8.0)); bwt /= (bwt.x + bwt.y + bwt.z);
        vec2 u1 = bp.zy, u2 = bp.xz, u3 = bp.xy;
        if (cls == 1 || cls == 9) {                             // skin: faint mottling, light that wraps softly
            float m = noise(bp.xy * 40.0 + bp.z * 17.0) * 0.5 + noise(bp.zy * 90.0) * 0.5;
            base *= 0.94 + m * 0.1;
            // stubble: fine, even stippling (both projections at the same scale, so it is never stretched into streaks)
            if (cls == 9) { float sb = noise(vec2(ang * 0.17, bp.y) * 520.0) * 0.5 + noise(bp.xz * 520.0) * 0.5; base *= 1.0 - smoothstep(0.5, 0.7, sb) * 0.18; }
            wrap = 0.35; specAmt = 0.06; specPow = 20.0;
        } else if (cls == 2 || cls == 8) {                      // shirts: the weave, and soft folds
            float d = bwt.x * texture(charCotton, u1 / 0.12).r + bwt.y * texture(charCotton, u2 / 0.12).r + bwt.z * texture(charCotton, u3 / 0.12).r;
            vec3 t = bwt.x * texture(charCottonN, u1 / 0.12).xyz + bwt.y * texture(charCottonN, u2 / 0.12).xyz + bwt.z * texture(charCottonN, u3 / 0.12).xyz;
            t = t * 2.0 - 1.0;
            n = normalize(n + (t.x * tw + t.y * bw) * 0.45);
            float fold = noise(vec2(ang * 6.0, bp.y * 9.0));
            if (cls == 8) {
                vec3 ck = bwt.x * texture(charCheck, u1 / 0.3).rgb + bwt.y * texture(charCheck, u2 / 0.3).rgb + bwt.z * texture(charCheck, u3 / 0.3).rgb;
                base *= ck / max(charCheckAvg, vec3(0.05));
            }
            base *= mix(1.0, d / max(charAvg.x, 0.05), 0.5) * (0.9 + fold * 0.2);
            wrap = 0.15;
        } else if (cls == 3) {                                  // trousers: a twill, its diagonal rib, folds
            float d = bwt.x * texture(charTwill, u1 / 0.09).r + bwt.y * texture(charTwill, u2 / 0.09).r + bwt.z * texture(charTwill, u3 / 0.09).r;
            vec3 t = bwt.x * texture(charTwillN, u1 / 0.09).xyz + bwt.y * texture(charTwillN, u2 / 0.09).xyz + bwt.z * texture(charTwillN, u3 / 0.09).xyz;
            t = t * 2.0 - 1.0;
            n = normalize(n + (t.x * tw + t.y * bw) * 0.4);
            float rib = sin((cyl.x + cyl.y) * 260.0) * 0.5 + 0.5;
            float fold = noise(vec2(ang * 5.0, bp.y * 7.0));
            base *= mix(1.0, d / max(charAvg.y, 0.05), 0.45) * (0.95 + rib * 0.07) * (0.9 + fold * 0.2);
            wrap = 0.1;
        } else if (cls == 4) {                                  // hair: strands, and a sheen across them
            float st = noise(vec2(ang * 70.0, bp.y * 5.0)) * 0.6 + noise(vec2(ang * 170.0, bp.y * 9.0)) * 0.4;
            base *= 0.6 + st * 0.7;
            aniso = true; specAmt = 0.3; specPow = 60.0;
        } else if (cls == 6) {                                  // leather: grain and a polish
            float d = texture(charLeather, vec2(bp.x + bp.y, bp.z) / 0.12).r;
            base *= mix(1.0, d / max(charAvg.z, 0.05), 0.5);
            specAmt = 0.35; specPow = 28.0;
        } else if (cls == 7) {                                  // metal: watch, kada, chain, buckle
            specAmt = 0.6; specPow = 50.0;
        }
    } else if (surface == 13) {           // a modelled prop: its own colour texture
        base *= texture(texture0, fragUV).rgb;
    } else if (texOn == 1) {       // a real material, projected along the axes the surface faces
        // (boxes are stretched and turned freely: world-space projection needs no texture coordinates)
        vec3 w = pow(abs(n), vec3(6.0)); w /= (w.x + w.y + w.z);
        vec3 p = fragPos / texScale;
        vec3 alb = vec3(0.0), nn = vec3(0.0);
        if (w.x > 0.02) {
            vec2 uv = p.zy; alb += w.x * texture(texAlb, uv).rgb;
            vec3 t = texture(texNrm, uv).xyz * 2.0 - 1.0; t = vec3(t.xy + n.zy, abs(t.z) * n.x); nn += w.x * t.zyx;
        }
        if (w.y > 0.02) {
            vec2 uv = p.xz; alb += w.y * texture(texAlb, uv).rgb;
            vec3 t = texture(texNrm, uv).xyz * 2.0 - 1.0; t = vec3(t.xy + n.xz, abs(t.z) * n.y); nn += w.y * t.xzy;
        }
        if (w.z > 0.02) {
            vec2 uv = p.xy; alb += w.z * texture(texAlb, uv).rgb;
            vec3 t = texture(texNrm, uv).xyz * 2.0 - 1.0; t = vec3(t.xy + n.xy, abs(t.z) * n.z); nn += w.z * t.xyz;
        }
        n = normalize(nn);
        base *= alb / max(texAvg, vec3(0.03));
    }
    // the procedural patterns, for surfaces without a material file
    if (texOn == 1 || surface == 13) {
    } else if (surface == 1) {     // concrete slabs
        float v = noise(fragPos.xz * 1.3) * 0.55 + noise(fragPos.xz * 7.0) * 0.25 + noise(fragPos.xz * 0.25) * 0.4;
        vec2 g = abs(fract(fragPos.xz / 4.0) - 0.5);
        float seam = smoothstep(0.485, 0.5, max(g.x, g.y));
        float stain = smoothstep(0.62, 0.8, noise(fragPos.xz * 0.35 + 7.0));
        base *= (0.72 + v * 0.35) * (1.0 - seam * 0.4) * (1.0 - stain * 0.3);
    } else if (surface == 2) {     // grass
        float v = noise(fragPos.xz * 0.5) * 0.6 + noise(fragPos.xz * 6.0) * 0.4;
        base *= 0.7 + v * 0.55;
    } else if (surface == 3) {     // terrace tiles
        vec2 c = floor(fragPos.xz / 0.8);
        float chk = hash(c);
        vec2 g = abs(fract(fragPos.xz / 0.8) - 0.5);
        float seam = smoothstep(0.46, 0.5, max(g.x, g.y));
        float dirt = noise(fragPos.xz * 0.6);
        base *= (0.85 + chk * 0.18) * (1.0 - seam * 0.45) * (0.8 + dirt * 0.3);
    } else if (surface == 4) {     // asphalt
        float v = noise(fragPos.xz * 9.0) * 0.6 + noise(fragPos.xz * 0.7) * 0.4;
        float wet = smoothstep(0.6, 0.75, noise(fragPos.xz * 0.3 + 3.0));
        base *= 0.78 + v * 0.35 - wet * 0.15;
    } else if (surface == 5) {     // wooden planks
        float plank = floor(fragPos.z / 0.45);
        float v = hash(vec2(plank, 3.0));
        float seam = smoothstep(0.42, 0.5, abs(fract(fragPos.z / 0.45) - 0.5));
        float grain = noise(vec2(fragPos.x * 0.7 + v * 10.0, fragPos.z * 14.0));
        base *= (0.78 + v * 0.3 + grain * 0.15) * (1.0 - seam * 0.5);
    } else if (surface == 6) {     // dirt / playground
        float v = noise(fragPos.xz * 1.1) * 0.55 + noise(fragPos.xz * 8.0) * 0.3 + noise(fragPos.xz * 0.2) * 0.3;
        base *= 0.7 + v * 0.45;
    } else if (surface == 7) {     // brick wall
        vec2 uv = wallUV(n);
        float row = floor(uv.y / 0.22);
        uv.x += mod(row, 2.0) * 0.25;
        vec2 cell = vec2(floor(uv.x / 0.5), row);
        vec2 f = vec2(fract(uv.x / 0.5), fract(uv.y / 0.22));
        float mortar = 1.0 - step(0.06, f.x) * step(0.1, f.y);
        base *= mix(0.8 + hash(cell) * 0.3, 0.55, mortar);
    } else if (surface == 8) {     // corrugated sheet metal
        vec2 uv = wallUV(n);
        float ridge = sin(uv.x * 22.0) * 0.5 + 0.5;
        float rust = smoothstep(0.55, 0.85, noise(uv * vec2(0.8, 1.6)));
        base *= 0.78 + ridge * 0.28;
        base = mix(base, base * vec3(1.25, 0.8, 0.55), rust * 0.6);
    }
    // emissive and windowed surfaces (on top of a material, if the surface has one: plastered walls with windows)
    if (surface == 9) {            // emissive / unlit
        unlit = true;
    } else if (surface == 11) {    // night skyline windows (emissive)
        vec2 uv = wallUV(n);
        vec2 cell = floor(uv / vec2(1.6, 2.4));
        vec2 f = fract(uv / vec2(1.6, 2.4));
        float win = step(0.2, f.x) * step(f.x, 0.8) * step(0.25, f.y) * step(f.y, 0.75);
        float lit = step(0.58, hash(cell + vec2(n.x * 13.0, n.z * 7.0)));
        vec3 wc = mix(vec3(1.0, 0.82, 0.5), vec3(0.65, 0.85, 1.0), hash(cell * 1.7));
        base = mix(base * 0.35, mix(base * 0.5, wc, lit), win);
        unlit = true;
    } else if (surface == 12) {    // day windows on buildings (lit)
        vec2 uv = wallUV(n);
        vec2 f = fract(uv / vec2(2.0, 2.6));
        float win = step(0.22, f.x) * step(f.x, 0.78) * step(0.3, f.y) * step(f.y, 0.8);
        base = mix(base, vec3(0.32, 0.42, 0.5), win);
    }

    vec3 col;
    if (unlit) {
        col = base;
    } else {
        float up = n.y * 0.5 + 0.5;
        vec3 amb = mix(ambGround, ambSky, up);
        vec3 L = normalize(-sunDir);
        float ndl = max((dot(n, L) + wrap) / (1.0 + wrap), 0.0);
        float sh = shadowFactor(n, L);
        col = base * (amb * mix(0.72, 1.0, sh) + sunColor * ndl * sh);
        if (specAmt > 0.0)
        {   // highlights: a soft one on skin and leather, one running across the strands on hair
            vec3 Vs = normalize(viewPos - fragPos);
            vec3 Hs = normalize(L + Vs);
            float sp;
            if (aniso)
            {
                vec3 T = vec3(0.0, 1.0, 0.0) - n * n.y;
                T = dot(T, T) > 1e-6 ? normalize(T) : vec3(1.0, 0.0, 0.0);
                float th = dot(T, Hs);
                sp = pow(sqrt(max(0.0, 1.0 - th * th)), specPow);
            }
            else sp = pow(max(dot(n, Hs), 0.0), specPow);
            col += sunColor * sp * specAmt * sh * step(0.0, dot(n, L));
        }
        for (int i = 0; i < 8; i++)
        {
            if (i >= lightCount) break;
            vec3 d = lightPos[i].xyz - fragPos;
            float dist = length(d);
            float att = clamp(1.0 - dist / lightPos[i].w, 0.0, 1.0);
            att *= att;
            float nd = max(dot(n, d / max(dist, 0.001)), 0.0) * 0.75 + 0.25;
            col += base * lightCol[i].rgb * lightCol[i].a * att * nd * mix(0.4, 1.0, sh);
        }
        vec3 V = normalize(viewPos - fragPos);
        float rim = pow(1.0 - max(dot(n, V), 0.0), 3.0);
        col += rim * 0.18 * ambSky;
        if (n.y < 0.8) col *= mix(0.62, 1.0, clamp(fragPos.y * 1.1, 0.0, 1.0));
    }

    col = mix(col, col * vec3(1.55, 1.2, 1.1) + vec3(0.07, 0.02, 0.0), flash); // impact flash keeps the shading (no ghostly white-out)
    float dist = length(viewPos - fragPos);
    float fog = 1.0 - exp(-pow(dist * fogDensity, 1.6));
    col = mix(col, fogColor, clamp(fog, 0.0, 1.0));
    finalColor = vec4(col, colDiffuse.a);
}";
}
