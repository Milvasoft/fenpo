// The scenes around a photo thrown from the phone (Fenpo.Core.Motion.ThrowShow.Scene names the entry point).
// One picture is a function of time only. Lengths are pixels, y down. What comes out is premultiplied: colour without
// alpha is light added to the desktop, and the desktop itself is bent by drawing a still of it.

cbuffer Moment : register(b0)
{
    float2 Size;       // The area.
    float2 Entry;      // Where the photo comes in, on the lower edge.
    float2 Rest;       // Where it stays.
    float2 Photo;      // Its centre now.
    float2 Half;       // Half its size now.
    float Turn;        // Radians, clockwise.
    float Opacity;
    float Time;        // Seconds since it came in.
    float Length;      // When it rests.
    float End;         // When everything is gone.
    float Unit;        // Side of the square it turns in; all sizes follow it.
    float HasDesktop;
    float HasPicture;
    float Zoom;        // The photo's scale now.
    float Bare;        // The picture is an icon: no card, no edge.
};

Texture2D Picture : register(t0);
Texture2D Desktop : register(t1);
SamplerState Smooth : register(s0);

static const float Pi = 3.14159265;
static const float3 Bloom = float3(0.93, 0.30, 0.48);
static const float3 Dusk = float3(0.33, 0.36, 0.98);
static const float3 Cream = float3(1.0, 0.95, 0.89);
static const float3 Leaf = float3(0.22, 0.80, 0.60);

struct Pixel
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
};

Pixel Corner(uint id : SV_VertexID)
{
    Pixel o;
    o.uv = float2((id << 1) & 2, id & 2);
    o.position = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

// ---- Numbers ----

float Hash(float n) { return frac(sin(n * 127.1) * 43758.5453); }
float Hash2(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

float Noise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * f * (f * (f * 6 - 15) + 10);
    return lerp(lerp(Hash2(i), Hash2(i + float2(1, 0)), f.x), lerp(Hash2(i + float2(0, 1)), Hash2(i + 1), f.x), f.y);
}

float Clouds(float2 p)
{
    float sum = 0, size = 0.5;
    [unroll] for (int i = 0; i < 4; i++)
    {
        sum += size * Noise(p);
        p = mul(float2x2(1.6, 1.2, -1.2, 1.6), p) + 7.3;
        size *= 0.5;
    }
    return sum;
}

float Part(float from, float to) { return saturate((Time - from) / (to - from)); }
float Out(float x) { x = 1 - x; return 1 - x * x * x; }
float2 Spin(float2 p, float a) { float s, c; sincos(a, s, c); return float2(p.x * c - p.y * s, p.x * s + p.y * c); }
float Bell(float x) { return exp(-x * x); }

// ---- Layers ----

void Over(inout float4 to, float4 from) { to = from + to * (1 - from.a); }

// Light: mostly added, and with a little body so it is still seen on a white window.
void Glow(inout float4 to, float3 light)
{
    light = max(light, 0);
    float most = max(light.r, max(light.g, light.b));
    float body = 1 - exp(-most * 0.75);
    float3 shown = 1 - exp(-light * 1.5);
    to = float4(to.rgb * (1 - body * 0.55) + shown, to.a + (1 - to.a) * body * 0.72);
}

float3 Screen(float2 at) { return Desktop.SampleLevel(Smooth, clamp(at, 1, Size - 1) / Size, 0).rgb; }

// The desktop seen through something. Less of it means less bent, not half seen: two pictures over each other look
// blurred. Where nearly nothing is bent the desktop itself stays.
void Bend(inout float4 to, float2 p, float2 by, float amount, float3 tint)
{
    if (HasDesktop < 0.5) return;
    amount = saturate(amount);
    by *= amount;
    tint = lerp(1, tint, amount);
    float a = smoothstep(0.3, 1.2, length(by) + 40 * dot(abs(1 - tint), 0.3333));
    if (a <= 0) return;
    float3 seen;
    seen.r = Screen(p + by * 1.05).r;
    seen.g = Screen(p + by).g;
    seen.b = Screen(p + by * 0.95).b;
    Over(to, float4(seen * tint * a, a));
}

float Card(float2 q, float2 h, float r) { float2 d = abs(q) - h + r; return length(max(d, 0)) + min(max(d.x, d.y), 0) - r; }

// The photo with its round corners, as the window shows it once it rests; an icon has none. "by" moves what is seen in it.
float4 Shot(float2 p, float2 by)
{
    float2 q = Spin(p - Photo, -Turn);
    float inside = saturate(0.5 - Card(q, Half, Bare > 0.5 ? 0 : 12 * Unit / 340 * Zoom));
    if (inside <= 0) return 0;
    float2 uv = (q + by) / (2 * max(Half, 1)) + 0.5;
    float4 seen = HasPicture > 0.5 ? Picture.SampleLevel(Smooth, saturate(uv), 0) : 0;
    if (Bare > 0.5) return seen * inside * Opacity;
    return float4(float3(0.106, 0.122, 0.231) * (1 - seen.a) + seen.rgb, 1) * inside * Opacity;
}

void Shade(inout float4 to, float2 p, float strength)
{
    float2 q = Spin(p - Photo - float2(0, Unit * 0.03), -Turn);
    float d = Card(q, Half, Unit * 0.04) / (Unit * 0.12);
    float a = strength * Opacity * 0.38 * (1 - Bare) * Bell(max(d, 0) * 1.5) * (1 - Part(End - 0.3, End));
    Over(to, float4(0, 0, 0, a));
}

// The way in: the lower edge lights up where the photo comes from and the screen gives way around it.
void Opening(inout float4 to, float2 p, float3 tone, float until)
{
    float open = Out(Part(0, 0.16)) * (1 - smoothstep(until * 0.55, until, Time));
    if (open <= 0) return;
    float2 d = (p - Entry) / Unit;
    float up = -d.y;
    float wide = 0.35 + 0.75 * open;
    float across = Bell(d.x / wide);
    float wave = sin(up * 34 - Time * 26 + Noise(float2(d.x * 5, Time * 3)) * 2);
    float2 by = float2(d.x * 0.35, 0.16 + 0.03 * wave) * Unit * across * exp(-up * 5.5) * open;
    Bend(to, p, by, across * exp(-up * 3.5) * open * 3, 1 + tone * 0.05);
    float flicker = 0.85 + 0.15 * Noise(float2(d.x * 9 + Time * 14, Time * 22));
    float ray = pow(saturate(Noise(float2(d.x * 7, Time * 2.2)) * 1.25), 3);
    float lit = exp(-up * 110) * across * 3.2;
    float haze = exp(-up * 7) * across * 0.55 + exp(-up * 2.6) * Bell(d.x / (wide * 0.7)) * ray * 0.9;
    Glow(to, (lerp(tone, 1.0, 0.75) * lit + tone * haze) * open * flicker);
}

// Sparks: they start at "from" at "born" and fall. One is drawn as a short streak along its way.
float Spark(float2 p, float2 from, float2 speed, float fall, float age, float size)
{
    float2 at = from + speed * age + float2(0, fall * age * age * 0.5);
    float2 going = speed + float2(0, fall * age);
    float fast = length(going);
    float2 along = going / max(fast, 1);
    float2 d = p - at;
    float far = dot(d, along), side = dot(d, float2(-along.y, along.x));
    float tail = size * 1.2 + fast * 0.018;
    far = far > 0 ? far / size : far / tail;
    return exp(-(far * far + side * side / (size * size)) * 1.6);
}

// ---- Water: the photo breaks through a surface and the whole screen ripples ----

float2 Wave(float2 p, float2 from, float age, float high, out float crest)
{
    crest = 0;
    if (age <= 0) return 0;
    float2 d = p - from;
    float far = max(length(d), 1);
    float at = (far - age * Unit * 3.3) / (Unit * 0.34);
    float shape = Bell(at) * high * exp(-age * 1.9);
    crest = shape * cos(at * 5.2);
    return d / far * shape * sin(at * 5.2);
}

float4 Water(Pixel i) : SV_Target
{
    float2 p = i.position.xy;
    float4 to = 0;
    float c1, c2, c3;
    float2 slope = Wave(p, Entry, Time, 1.0, c1) + Wave(p, Entry, Time - 0.17, 0.6, c2) + Wave(p, Rest, Time - Length * 0.78, 0.8, c3);
    float crest = c1 + c2 + c3;
    float2 seen = -slope * Unit * 0.13;
    float shine = pow(saturate(dot(normalize(float3(slope * 1.5, 1)), normalize(float3(-0.45, -0.62, 0.62)))), 26);
    float body = saturate(length(slope) * 1.6 + abs(crest) * 0.8);
    Bend(to, p, seen, body * 2.4, 1 + crest * float3(0.05, 0.10, 0.14));
    Glow(to, float3(0.75, 0.92, 1) * shine * body * 1.1 + float3(0.25, 0.6, 1) * saturate(crest) * 0.16);

    // The surface at the lower edge, pulled up by the photo and falling back.
    float x = (p.x - Entry.x) / Unit;
    float rise = 0.62 * Bell((Time - 0.16) / 0.17) + 0.16 * Bell((Time - 0.5) / 0.2) * cos(x * 6);
    float calm = 1 - smoothstep(0.75, 1.25, Time);
    float level = calm * Out(Part(0, 0.1)) * (rise * Bell(x / 0.42) + 0.10 * Bell(x / 1.5) + 0.035 * sin(x * 11 - Time * 13) * Bell(x / 1.6));
    float under = (p.y - (Size.y - level * Unit)) / Unit;
    float wet = smoothstep(0, 2.5 / Unit, under);
    if (wet > 0)
    {
        float2 w = float2(x * 5, under * 7 + Time * 1.5);
        float n = Clouds(w + Time) - 0.47;
        Bend(to, p, float2(n * 0.35, 0.12 + n * 0.2) * Unit, wet * 0.96, float3(0.55, 0.83, 1.0));
        float net = pow(saturate(1 - abs(Noise(w * 1.5 + n * 3 + Time * 2) - 0.5) * 3.4), 4);
        Glow(to, wet * (float3(0.10, 0.45, 0.75) * 0.30 + float3(0.6, 0.95, 1) * net * 0.20));
        Glow(to, wet * float3(0.85, 0.97, 1) * exp(-under * 55) * 1.3);
    }

    Shade(to, p, 1);
    float4 shot = Shot(p, slope * Unit * 0.12);
    Over(to, shot);
    float2 q = Spin(p - Photo, -Turn);
    float on = shot.a;
    // A film of water runs off it.
    float film = 1 - smoothstep(0.25, Length * 0.95, Time);
    float drip = Clouds(float2(q.x / Unit * 16, q.y / Unit * 4 - Time * 5));
    Glow(to, on * film * (pow(saturate(drip * 1.45), 9) * 0.9 + 0.10) * float3(0.7, 0.93, 1));

    [loop] for (int k = 0; k < 30; k++)
    {
        float born = 0.05 + 0.16 * Hash(k + 1.7);
        float age = Time - born;
        if (age <= 0 || age > 1.25) continue;
        float2 from = Entry + float2((Hash(k + 9.1) - 0.5) * 0.7, -0.1) * Unit;
        float2 speed = float2((Hash(k + 3.3) - 0.5) * 4.2, -2.1 - 3.0 * Hash(k + 5.9)) * Unit;
        float2 at = from + speed * age + float2(0, 6.5 * Unit * age * age * 0.5);
        float size = Unit * (0.012 + 0.030 * pow(Hash(k + 4.4), 2)) * (1 - 0.45 * age);
        float2 d = (p - at) / size;
        float r = length(d);
        if (r > 1.3) continue;
        float drop = smoothstep(1.08, 0.92, r);
        Bend(to, p, -d * size * 3.2, drop, float3(0.80, 0.95, 1.05));
        Over(to, float4(0.05, 0.22, 0.42, 1) * drop * pow(saturate(r), 6) * 0.45);
        Glow(to, drop * (pow(r, 5) * 0.25 + 1.6 * Bell(length(d + float2(0.35, 0.42)) * 4.5)) * float3(0.85, 0.97, 1));
    }

    return to;
}

// ---- Comet: burning gas behind the photo, and a shock where it stops ----

// Something that burns: light, and thick enough to be seen before a white window.
void Burn(inout float4 to, float3 colour, float heat)
{
    float a = saturate(1 - exp(-heat * 2.3));
    Over(to, float4(colour * a, a * 0.94));
}

float4 Comet(Pixel i) : SV_Target
{
    float2 p = i.position.xy;
    float4 to = 0;
    Opening(to, p, float3(1.0, 0.42, 0.30), 0.55);
    float2 way = Photo - Entry;
    float gone = max(length(way), 1);
    float2 up = way / gone;
    float2 d = p - Photo;
    float behind = -dot(d, up) / Unit;
    float side = dot(d, float2(-up.y, up.x)) / Unit;
    float out_ = Part(Length * 0.72, Length + 0.55);
    float tail = lerp(min(gone / Unit + 0.5, 3.1), 0.35, Out(out_));
    float heat = Out(Part(0.02, 0.2)) * (1 - smoothstep(0.35, 1, out_));

    if (heat > 0 && behind > -1.2 && behind < tail + 0.6 && abs(side) < 1.6)
    {
        float along = saturate(behind / tail);
        float2 flow = float2(side * 3.1, behind * 1.7 - Time * 9);
        float swirl = Clouds(flow + Clouds(flow * 0.7 + 3.1) * 1.5);
        float wide = 0.60 * (1 - along * 0.68) * smoothstep(-0.62, 0.05, behind);
        float s = side + (swirl - 0.47) * (0.22 + 0.75 * along);
        float gas = saturate(1.35 - abs(s) / max(wide, 0.02)) * (1 - along) * smoothstep(-0.55, -0.1, behind);
        float hot = pow(gas, 1.6) * (0.10 + 2.0 * smoothstep(0.18, 0.66, swirl)) * heat;
        float3 fire = lerp(float3(0.30, 0.10, 0.62), float3(0.90, 0.13, 0.36), smoothstep(0.05, 0.30, hot));
        fire = lerp(fire, float3(1.0, 0.42, 0.16), smoothstep(0.25, 0.65, hot));
        fire = lerp(fire, float3(1.0, 0.80, 0.42), smoothstep(0.60, 1.05, hot));
        fire = lerp(fire, float3(1.0, 0.98, 0.90), smoothstep(1.0, 1.7, hot));
        // The air beside it shimmers.
        Bend(to, p, (swirl - 0.47) * float2(0.16, 0.11) * Unit, heat * smoothstep(1.0, 0.45, abs(side)) * (1 - along), 1);
        Burn(to, fire, hot * 1.9);
        Glow(to, fire * hot * 0.25);
        float bow = length(float2(side, behind * 0.9));
        Glow(to, float3(1.0, 0.34, 0.26) * exp(-bow * bow * 4.2) * heat * 0.55);
    }

    [loop] for (int k = 0; k < 44; k++)
    {
        float born = 0.04 + Length * 0.8 * pow((k + 0.5) / 44, 1.5);
        float age = Time - born;
        float life = 0.35 + 0.55 * Hash(k + 2.2);
        if (age <= 0 || age > life) continue;
        float left = 1 - born / Length;
        float2 from = Entry + (Rest - Entry) * (1 - left * left * left) + float2(Hash(k + 7.7) - 0.5, Hash(k + 6.1) * 0.5) * Unit * 0.55;
        float2 speed = float2((Hash(k + 1.1) - 0.5) * 1.6, 0.3 + Hash(k + 5.5) * 0.9) * Unit;
        float fade = 1 - age / life;
        float glint = Spark(p, from, speed, Unit * 1.1, age, Unit * (0.005 + 0.007 * Hash(k + 8.8)));
        Burn(to, lerp(float3(1, 0.25, 0.2), float3(1, 0.86, 0.55), fade), glint * fade * 1.6);
    }

    // Where it stops.
    float hit = Time - Length * 0.80;
    if (hit > 0)
    {
        float2 e = p - Rest;
        float far = max(length(e), 1);
        float ring = (far - Unit * (0.45 + 1.9 * Out(saturate(hit / 0.7)))) / (Unit * 0.13);
        float strength = Bell(ring) * saturate(1 - hit / 0.62);
        Bend(to, p, -e / far * strength * Unit * 0.10, strength * 3, 1);
        Glow(to, float3(1.0, 0.55, 0.45) * strength * strength * 0.30);
    }

    Shade(to, p, 1);
    Over(to, Shot(p, 0));
    float2 q = Spin(p - Photo, -Turn);
    float rim = Card(q, Half, Unit * 0.035) / Unit;
    Glow(to, float3(1, 0.62, 0.42) * exp(-abs(rim) * 60) * heat * 0.8 * Opacity * (1 - Bare));
    return to;
}

// ---- Portal: a ring of light opens and the photo comes out of the depth behind it ----

float4 Portal(Pixel i) : SV_Target
{
    float2 p = i.position.xy;
    float4 to = 0;
    Opening(to, p, lerp(Bloom, Dusk, 0.5), 0.5);
    float open = Part(0.22, 0.62);
    float shut = Part(1.18, 1.62);
    float wide = Unit * 0.86 * (1 + 0.10 * sin(open * Pi) ) * Out(open) * (1 - shut * shut);

    // The light that runs from the edge to where it opens.
    float run = Part(0.05, 0.34);
    if (run > 0 && Time < 0.75)
    {
        float2 way = Rest - Entry;
        float far = max(length(way), 1);
        float2 u = way / far;
        float2 d = p - Entry;
        float along = dot(d, u) / far;
        float side = (dot(d, float2(-u.y, u.x)) / Unit) + (Noise(float2(along * 9 - Time * 12, 1)) - 0.5) * 0.16 * sin(saturate(along) * Pi);
        float head = Out(run);
        float lit = smoothstep(head, head - 0.02, along) * smoothstep(head - 0.55, head, along) * step(0, along) * (1 - Part(0.4, 0.75));
        Glow(to, (Cream * exp(-abs(side) * 130) * 1.8 + lerp(Dusk, Bloom, along) * exp(-abs(side) * 20) * 0.9) * lit);
    }

    if (wide > 1)
    {
        float2 d = p - Rest;
        float far = length(d);
        float2 u = d / max(far, 1);
        float angle = atan2(d.y, d.x);
        float r = far / wide;

        // The desktop is pulled around it.
        float pull = r > 1 ? exp(-(r - 1) * 3.1) : 0;
        float2 dragged = Spin(d, pull * 0.75) * (1 - pull * 0.30) - d;
        Bend(to, p, dragged, pull * 2.2 * smoothstep(0, 0.2, open), 1 - pull * 0.35);

        // Behind it: a tunnel of clouds that turns away into the dark.
        float ragged = r + (Clouds(float2(cos(angle), sin(angle)) * 2.6 + float2(Time * 1.7, -Time)) - 0.47) * 0.17;
        float hole = smoothstep(1.0, 0.94, ragged);
        if (hole > 0)
        {
            float deep = 1 / max(r, 0.05);
            float arm = angle + deep * 0.55 + Time * 1.5;
            float fog = Clouds(float2(cos(arm), sin(arm)) * 1.9 + float2(deep * 0.9 + Time * 2.6, deep * 0.4));
            float bright = smoothstep(0.30, 0.85, fog) * smoothstep(0.02, 0.75, r);
            float3 colour = float3(0.035, 0.03, 0.10) + lerp(Dusk * 0.75, Bloom, smoothstep(0.35, 0.72, fog)) * bright * 0.95;
            float2 cell = Spin(d, -Time * 0.5) / Unit * 15;
            float star = pow(Hash2(floor(cell)), 26) * Bell(length(frac(cell) - 0.5) * 6);
            colour += star * Cream * 1.6 + Cream * exp(-r * r * 26) * 0.55 * (1 - Part(0.7, 1.1));
            Over(to, float4(colour, 1) * hole);
        }

        // Its rim.
        float turn = angle * 3 + Time * 9;
        float flame = Clouds(float2(cos(angle + Time * 2.1), sin(angle + Time * 2.1)) * 3.4 + float2(0, r * 4 - Time * 3));
        float rim = abs(ragged - 0.98);
        float3 tone = lerp(Bloom, Dusk, 0.5 + 0.5 * sin(angle * 2 - Time * 5));
        float force = 0.35 + 0.65 * smoothstep(0.02, 0.35, open);
        Glow(to, (Cream * exp(-rim * 60) * 1.5 + tone * exp(-rim * 15) * (0.6 + 1.7 * flame) + tone * exp(-max(r - 1, 0) * 5) * 0.30 * step(0.9, r)) * force * (0.88 + 0.12 * sin(turn)));

        [loop] for (int k = 0; k < 36; k++)
        {
            float round_ = 0.38 + 0.34 * Hash(k + 0.6);
            float clock = Time - 0.3 - Hash(k + 3.0) * 0.35;
            float age = clock > 0 ? fmod(clock, round_) : -1;
            if (age < 0 || Time - age > 1.3) continue;
            float start = k * 2.399 + floor(clock / round_) * 1.7;
            float2 dir = float2(cos(start), sin(start));
            float glint = Spark(p, Rest + dir * wide * 0.98, (float2(-dir.y, dir.x) * 2.6 + dir * 0.9) * Unit * (0.7 + 0.6 * Hash(k + 5.0)), Unit * 1.6, age, Unit * 0.0065);
            float fade = 1 - age / round_;
            Glow(to, lerp(tone, Cream, fade) * glint * fade * 2.4);
        }
    }

    Shade(to, p, smoothstep(0.75, 1, Zoom));
    float2 q = p - Photo;
    float warm = 1 - Part(0.5, 1.15);
    float4 shot = Shot(p, Spin(q, warm * 0.9 * Bell(length(q) / (Unit * 0.3))) - q);
    shot.rgb = lerp(shot.rgb, shot.a * Cream, warm * 0.8);
    Over(to, shot);
    return to;
}

// ---- Black hole: the desktop bends around it, and it gives the photo back ----

float4 Hole(Pixel i) : SV_Target
{
    float2 p = i.position.xy;
    float4 to = 0;
    Opening(to, p, float3(1.0, 0.60, 0.32), 0.5);
    float grow = Out(Part(0.05, 0.55));
    float fall = Part(1.22, 1.56);
    float mass = grow * (1 - fall * fall * fall);
    float horizon = Unit * 0.27 * mass;
    float2 d = p - Rest;
    float far = max(length(d), 1);
    float2 u = d / far;

    if (horizon > 0.5)
    {
        // Light from behind it passes on both sides, so the desktop is seen squeezed and mirrored close to it.
        float ring = horizon * 1.9;
        float reach = Bell(far / (Unit * 1.75));
        float bend = ring * ring / far * smoothstep(0, 0.25, reach);
        float swirl = 0.7 * exp(-far / (Unit * 0.5)) * mass;
        float2 seen = Spin(d, swirl) - u * bend;
        Bend(to, p, seen - d, saturate(reach * 2.5) * 2, 1 - 0.55 * exp(-max(far - horizon, 0) / (Unit * 0.16)));
        Over(to, float4(0, 0, 0, smoothstep(horizon + 1.5, horizon - 1.5, far)));

        // The disc of hot gas. Seen almost from its edge: its far half appears lifted over the hole.
        float2 tilt = Spin(d, 0.30);
        [unroll] for (int half_ = 0; half_ < 2; half_++)
        {
            float lifted = half_ == 0 ? 1 : 0;
            float2 e = lifted > 0 ? float2(tilt.x, tilt.y) : float2(tilt.x, tilt.y * 4.6);
            float r = length(e) / max(horizon, 1);
            float a = atan2(e.y, e.x);
            float inner = lifted > 0 ? 1.12 : 1.55, outer = lifted > 0 ? 1.75 : 4.1;
            float band = smoothstep(inner, inner + 0.12, r) * smoothstep(outer, inner + 0.2, r);
            if (band <= 0) continue;
            float spin = a - Time * (9 / max(r, 0.7)) ;
            float streak = Clouds(float2(cos(spin), sin(spin)) * 1.6 + float2(r * 5.5, 0));
            float fine = Noise(float2(r * 26, spin * 1.2));
            float toward = 1 + 0.75 * -cos(a);
            float heat = band * (0.30 + 1.25 * streak) * (0.7 + 0.5 * fine) * toward;
            float3 colour = lerp(float3(0.95, 0.25, 0.22), float3(1.0, 0.66, 0.34), smoothstep(0.15, 0.7, heat));
            colour = lerp(colour, float3(1, 0.95, 0.86), smoothstep(0.7, 1.5, heat));
            float shown = lifted > 0 ? 0.85 : (tilt.y < 0 && far < horizon * 1.06 ? 0 : 1);
            Glow(to, colour * heat * 1.9 * shown * smoothstep(0.05, 0.5, grow));
        }

        float thin = abs(far - horizon * 1.07) / Unit;
        Glow(to, float3(1, 0.86, 0.70) * exp(-thin * 210) * 1.6 * mass);
        Glow(to, float3(1, 0.45, 0.30) * exp(-far / (Unit * 0.42)) * smoothstep(horizon, horizon * 1.3, far) * 0.55 * mass);
    }

    // It ends with a flash that runs over the screen.
    float hit = Time - 1.42;
    if (hit > 0)
    {
        float size = Unit * 2.4 * Out(saturate(hit / 0.5));
        float strength = Bell((far - size) / (Unit * 0.13)) * saturate(1 - hit / 0.5);
        Bend(to, p, -u * strength * Unit * 0.12, strength * 3, 1);
        Glow(to, float3(1, 0.72, 0.5) * (strength * 0.30 + Bell(far / (Unit * 0.75)) * exp(-hit * 9) * 1.5));
    }

    // Close to it the photo is drawn out towards it.
    Shade(to, p, smoothstep(0.8, 1, Zoom));
    float close = (1 - Part(1.32, 1.6)) * smoothstep(1.4, 0.2, length(Photo - Rest) / Unit);
    float2 c = p - Photo;
    float2 stretch = Spin(c, close * 1.1 * Bell(length(c) / (Unit * 0.22))) - c;
    float4 shot = Shot(p, stretch);
    shot.rgb *= lerp(1, float3(1.25, 0.86, 0.66), close * 0.6);
    Over(to, shot);
    return to;
}

// ---- Lightning: it strikes from the edge and leaves the photo behind ----

float Bolt(float2 p, float2 from, float2 to_, float seed, float rough)
{
    float2 way = to_ - from;
    float far = max(length(way), 1);
    float2 u = way / far;
    float2 d = p - from;
    float s = dot(d, u) / far;
    if (s < -0.02 || s > 1.02) return 1e4;
    float at = s * far / Unit;
    float off = (Noise(float2(at * 2.1, seed)) - 0.5) * 0.62 + (Noise(float2(at * 6.3, seed + 9)) - 0.5) * 0.25 + (Noise(float2(at * 19, seed + 17)) - 0.5) * 0.085 + (Noise(float2(at * 48, seed + 31)) - 0.5) * 0.03;
    off *= rough * smoothstep(0, 0.06, s) * smoothstep(1, 0.90, s);
    return abs(dot(d, float2(-u.y, u.x)) / Unit - off) + max(0, -s) + max(0, s - 1);
}

float4 Lightning(Pixel i) : SV_Target
{
    float2 p = i.position.xy;
    float4 to = 0;
    static const float3 blue = float3(0.42, 0.52, 1.0);
    Opening(to, p, blue, 0.75);
    static const float strikes[3] = { 0.10, 0.30, 0.52 };
    float flash = 0;

    // The strike pushes the screen away for a moment.
    float hit = Time - 0.54;
    if (hit > 0)
    {
        float2 d = p - Rest;
        float far = max(length(d), 1);
        float strength = Bell((far - Unit * (0.4 + 2.2 * Out(saturate(hit / 0.55)))) / (Unit * 0.12)) * saturate(1 - hit / 0.5);
        Bend(to, p, -d / far * strength * Unit * 0.10, strength * 3, 1);
        Glow(to, blue * strength * 0.30);
    }

    // The screen goes dark before a storm.
    Over(to, float4(0.01, 0.012, 0.04, 1) * 0.42 * Out(Part(0, 0.12)) * (1 - Part(0.60, 1.15)));

    [loop] for (int k = 0; k < 3; k++)
    {
        float age = Time - strikes[k];
        if (age < 0 || age > 0.34) continue;
        float down = saturate(age / 0.045);
        float force = (k == 2 ? 1.6 : 1.15) * exp(-age * 7) * (0.62 + 0.38 * step(0.42, Hash(floor(Time * 38) + k)));
        float seed = k * 13.7 + floor(age / 0.075) * 3.1;
        float2 from = Entry + float2((k - 1) * 0.55 * Unit, 0);
        float reached = dot(p - from, normalize(Rest - from)) / max(length(Rest - from), 1);
        float shown = step(reached, down);
        float main_ = Bolt(p, from, Rest, seed, 1);
        Glow(to, (Cream * exp(-main_ * 120) * 4.2 + blue * exp(-main_ * 24) * 2.0 + lerp(blue, Bloom, 0.45) * exp(-main_ * 7) * 0.42) * force * shown);

        [unroll] for (int b = 0; b < 3; b++)
        {
            float s = 0.22 + 0.2 * b + 0.1 * Hash(seed + b);
            float2 root = lerp(from, Rest, s);
            float2 dir = Spin(normalize(Rest - from), (b % 2 == 0 ? 1 : -1) * (0.45 + 0.5 * Hash(seed + b * 2.3)));
            float at = (s * length(Rest - from)) / Unit;
            float2 n = normalize(Rest - from);
            float off = (Noise(float2(at * 2.1, seed)) - 0.5) * 0.62 + (Noise(float2(at * 6.3, seed + 9)) - 0.5) * 0.25;
            root += float2(-n.y, n.x) * off * Unit;
            float side = Bolt(p, root, root + dir * Unit * (0.5 + 0.6 * Hash(seed + b * 5.1)), seed + 40 + b, 0.55);
            Glow(to, (Cream * exp(-side * 190) * 2.4 + blue * exp(-side * 32) * 1.1) * force * shown);
        }

        flash += force * (k == 2 ? 1 : 0.4);
    }

    float2 q = Spin(p - Photo, -Turn);
    float edge = (Bare > 0.5 ? length(q) - Half.x : Card(q, Half, Unit * 0.035)) / Unit;
    Glow(to, blue * flash * 0.5 * Bell(length(p - Rest) / (Unit * 1.7)));

    Shade(to, p, Part(0.6, 0.9));
    float4 shot = Shot(p, 0);
    float white = 1 - Part(0.56, 0.95);
    shot.rgb = lerp(shot.rgb, shot.a * float3(0.90, 0.94, 1.0), white * white);
    Over(to, shot);

    // What is left runs around its edge, or in a circle around an icon.
    float left = Part(0.54, 0.62) * (1 - Part(0.95, 1.4));
    if (left > 0)
    {
        float a = atan2(q.y / Half.y, q.x / Half.x);
        float tick = floor(Time * 24);
        float off = (Noise(float2(a * 5, tick)) - 0.5) * 0.10 + (Noise(float2(a * 17, tick + 5)) - 0.5) * 0.05;
        float arc = abs(edge - 0.015 - off);
        float on = smoothstep(0.52, 0.70, Noise(float2(a * 1.6 + tick * 0.7, Time * 5)));
        Glow(to, (Cream * exp(-arc * 260) * 2.4 + blue * exp(-arc * 38) * 1.0) * on * left);
        Glow(to, blue * exp(-abs(edge) * 16) * left * 0.5);
    }

    [loop] for (int n_ = 0; n_ < 30; n_++)
    {
        float age = Time - 0.54;
        float life = 0.35 + 0.45 * Hash(n_ + 2.0);
        if (age <= 0 || age > life) continue;
        float a = Hash(n_ + 4.0) * 2 * Pi;
        float glint = Spark(p, Rest + float2(cos(a) * Half.x, sin(a) * Half.y), float2(cos(a), sin(a) - 0.5) * Unit * (1.2 + 2.4 * Hash(n_ + 6.0)), Unit * 5, age, Unit * 0.006);
        float fade = 1 - age / life;
        Glow(to, lerp(blue, 1.0, fade) * glint * fade * 2.6);
    }

    return to;
}

// ---- Bubble: the photo rises in a soap bubble that bursts ----

float3 Film(float thick) { return 0.5 + 0.5 * cos(2 * Pi * (thick * float3(1.0, 1.22, 1.48) + float3(0.0, 0.10, 0.22))); }

void Soap(inout float4 to, float2 p, float2 at, float size, float seed, float tear)
{
    float2 d = p - at;
    float a = atan2(d.y, d.x);
    float round_ = size * (1 + 0.018 * sin(a * 2 + Time * 5 + seed) + 0.011 * sin(a * 3 - Time * 7 + seed));
    float r = length(d) / round_;
    if (r > 1.02) return;
    float inside = smoothstep(1.0, 1.0 - 2 / round_, r);
    float2 u = d / round_;
    float height = sqrt(saturate(1 - r * r));

    if (tear > 0)
    {
        // The film opens from the top.
        float open = Clouds(u * 3.2 + seed) * 0.55 + (u.y + 1) * 0.32;
        inside *= smoothstep(tear * 1.25 - 0.03, tear * 1.25, open);
    }

    float rim = pow(saturate(1 - height), 2.2);
    Bend(to, p, -u * pow(saturate(r), 6) * round_ * 0.55, inside * smoothstep(0.62, 0.9, r), 1);
    float2 flow = u * 1.7 + float2(Time * 0.25, -Time * 0.35) + seed;
    float thick = 0.55 + u.y * 0.85 + Clouds(flow + Clouds(flow * 1.6 + Time * 0.4) * 1.6) * 1.9 + (1 - height) * 0.9;
    float3 film = Film(thick);
    Glow(to, inside * film * (0.10 + 0.95 * rim) * 0.95);
    Glow(to, inside * Cream * pow(saturate(r), 26) * 0.55);

    // A window mirrored in it, twice.
    float2 w = (u - float2(-0.42, -0.50));
    w = Spin(w, 0.72);
    float pane = smoothstep(0.17, 0.12, abs(w.x)) * smoothstep(0.085, 0.045, abs(w.y + w.x * w.x * 0.9));
    Glow(to, inside * pane * Cream * 1.1);
    float2 v = Spin(u - float2(0.46, 0.55), 0.70);
    Glow(to, inside * smoothstep(0.14, 0.06, abs(v.x)) * smoothstep(0.045, 0.015, abs(v.y - v.x * v.x)) * Cream * 0.55);
}

float4 Bubble(Pixel i) : SV_Target
{
    float2 p = i.position.xy;
    float4 to = 0;
    Opening(to, p, lerp(Dusk, Leaf, 0.55), 0.6);
    float bursts = Length - 0.34;
    float burst = Time - bursts;

    [loop] for (int k = 0; k < 9; k++)
    {
        float born = 0.15 + 0.14 * k;
        float life = 0.9 + 0.7 * Hash(k + 1.0);
        float age = Time - born;
        if (age <= 0 || age > life) continue;
        float size = Unit * (0.035 + 0.085 * pow(Hash(k + 2.0), 2)) * Out(saturate(age / 0.2));
        float2 at = Entry + (Rest - Entry) * saturate(born / Length) * 0.8 + float2((Hash(k + 3.0) - 0.5) * 1.9 + 0.09 * sin(age * 6 + k), -age * (0.7 + 0.8 * Hash(k + 5.0))) * Unit;
        Soap(to, p, at, size, k * 3.7, smoothstep(life - 0.09, life, age) * 1.1);
    }

    Shade(to, p, Part(bursts, Length));
    Over(to, Shot(p, 0));
    float size = Unit * 0.60 * Out(Part(0, 0.25));
    if (burst < 0.13) Soap(to, p, Photo, size, 1.3, saturate(burst / 0.13) * 1.1);

    if (burst > 0)
    {
        float2 d = p - Rest;
        float far = max(length(d), 1);
        float strength = Bell((far - Unit * (0.6 + 0.8 * Out(saturate(burst / 0.4)))) / (Unit * 0.07)) * saturate(1 - burst / 0.4);
        Bend(to, p, -d / far * strength * Unit * 0.06, strength * 3, 1);
        Glow(to, Film(far / Unit * 2 + burst) * strength * 0.30);

        [loop] for (int n = 0; n < 46; n++)
        {
            float life = 0.28 + 0.34 * Hash(n + 0.5);
            float age = burst - 0.05 * Hash(n + 8.0);
            if (age <= 0 || age > life) continue;
            float a = (n + Hash(n + 3.0)) * 2 * Pi / 46;
            float2 dir = float2(cos(a), sin(a));
            float glint = Spark(p, Rest + dir * Unit * 0.60, dir * Unit * (0.5 + 1.5 * Hash(n + 6.0)), Unit * 3, age, Unit * (0.004 + 0.006 * Hash(n + 9.0)));
            float fade = 1 - age / life;
            Glow(to, lerp(Film(n * 0.21), Cream, 0.45) * glint * fade * 2.0);
        }
    }

    return to;
}
