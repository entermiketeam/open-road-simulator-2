'use strict';
// Browser front-end: draws what the C# solver computes, sends the driver's input back.
// No physics happens here; every vertex of a car is a physics node streamed from the server.

const $ = id => document.getElementById(id);
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));

// ---------------------------------------------------------------- settings
const DEFAULT_LIVERY = { team: 'Thunder Road Racing', name: 'Rookie', num: 20, c1: [0.06, 0.07, 0.09], c2: [0.98, 0.76, 0.12], sp1: 'VOLTA', sp2: 'MAXGRIP', design: 'twenty' };
const S = { quality: 2, scale: 100, volume: 60, sens: 100, fov: 60, dist: 7, hz: 2000, manual: 1, smooth: 1, look: 0, car: 'pickup', scenario: 'proving_ground', speed: 50, traffic: 36, police: 1, tv: 2, field: 50, laps: 8, livery: null };
try {
  const saved = JSON.parse(localStorage.getItem('crashsim') || '{}');
  // settings saved before the town got its endless traffic: the old handful of cars gives way to the new default
  if (saved.tv !== 2) { delete saved.traffic; saved.tv = 2; }
  Object.assign(S, saved);
} catch (e) { /* storage unavailable */ }
S.livery = Object.assign({}, DEFAULT_LIVERY, S.livery || {});
const save = () => { try { localStorage.setItem('crashsim', JSON.stringify(S)); } catch (e) { /* ignore */ } };

// ---------------------------------------------------------------- small vector helpers
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const add = (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
const mul = (a, s) => [a[0] * s, a[1] * s, a[2] * s];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const len = a => Math.hypot(a[0], a[1], a[2]);
const norm = a => { const l = len(a) || 1; return [a[0] / l, a[1] / l, a[2] / l]; };
const lerp3 = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];

// The world is left-handed (x right, y up, z forward), as in Unity.
function viewProj(eye, target, up, fovDeg, aspect) {
  const f = norm(sub(target, eye)), s = norm(cross(up, f)), u = cross(f, s);
  const t = 1 / Math.tan(fovDeg * Math.PI / 360), n = 0.08, far = MapView.active ? 4000 : 900;
  const a = -(far + n) / (far - n), b = -2 * far * n / (far - n);
  // rows of the view matrix: s, u, -f; then perspective
  const v = [s, u, mul(f, -1)].map(r => [r[0], r[1], r[2], -dot(r, eye)]);
  const p = [[t / aspect, 0, 0, 0], [0, t, 0, 0], [0, 0, a, b], [0, 0, -1, 0]];
  const m = new Float32Array(16);
  for (let r = 0; r < 4; r++) for (let c = 0; c < 4; c++) {
    let x = 0;
    for (let k = 0; k < 3; k++) x += p[r][k] * v[k][c];
    if (c === 3) x += p[r][3];
    m[c * 4 + r] = x;
  }
  return m;
}

// ---------------------------------------------------------------- WebGL
const canvas = $('gl');
const gl = canvas.getContext('webgl2', { antialias: true, alpha: false });
if (!gl) { document.body.innerHTML = '<h2 style="padding:40px">This browser does not support WebGL 2. Open the game in an up-to-date Safari or Chrome.</h2>'; throw new Error('no webgl2'); }
function shader(type, src) {
  const s = gl.createShader(type);
  gl.shaderSource(s, src); gl.compileShader(s);
  if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
  return s;
}
const prog = gl.createProgram();
gl.attachShader(prog, shader(gl.VERTEX_SHADER, `#version 300 es
layout(location=0) in vec3 aPos; layout(location=1) in vec3 aNor; layout(location=2) in vec4 aCol; layout(location=3) in vec3 aUV; layout(location=4) in float aMat;
layout(location=5) in vec4 aInst; layout(location=6) in vec4 aInst2;
uniform mat4 uVP; uniform vec4 uMats[64]; uniform highp int uMode; uniform float uTime; uniform vec3 uEye; uniform float uVegR, uSkyR;
out vec3 vPos; out vec3 vNor; out vec4 vCol; out vec3 vUV; out vec4 vMat;
void main(){
  vec3 p = aPos, n = aNor; vec4 col = aCol;
  if (uMode == 13) {
    // one copy of a grass tuft or a shrub: turned, sized, swaying in the wind (more at the tips), fading out at the edge of its patch
    float c = cos(aInst2.x), s = sin(aInst2.x), fade = 1.0 - smoothstep(uVegR * 0.6, uVegR, distance(aInst.xz, uEye.xz));
    vec3 q = vec3(p.x * c - p.z * s, p.y, p.x * s + p.z * c) * aInst.w * fade;
    q.xz += vec2(sin(uTime * 1.9 + aInst.x * 0.31 + aInst.z * 0.17), cos(uTime * 1.4 + aInst.z * 0.29 + aInst.x * 0.11)) * 0.1 * p.y * p.y * aInst.w;
    p = aInst.xyz + q; n = vec3(n.x * c - n.z * s, n.y, n.x * s + n.z * c);
    col.rgb *= aInst2.y;
  } else if (uMode == 12) p = uEye + aPos * uSkyR;   // the sky: a box that always surrounds the eye
  vPos = p; vNor = n; vCol = col; vUV = aUV; vMat = uMats[int(aMat + 0.5)]; gl_Position = uVP * vec4(p, 1.0);
}`));
// Modes: 0 legacy lit (smoke), 1 the test ground, 2 unlit, 3 workshop concrete floor, 4 physically based (cars, props and
// the whole map, painted in detail by surface kind), 5 painted block wall, 9 water, 12 sky, 13 grass and shrubs.
// 1 and 3-13 work in linear light, are lit by the sun (with its shadow map) or the workshop's lamps, and tone mapped at the end.
gl.attachShader(prog, shader(gl.FRAGMENT_SHADER, `#version 300 es
precision highp float; precision mediump sampler2DArray; precision highp sampler2DShadow;
in vec3 vPos; in vec3 vNor; in vec4 vCol; in vec3 vUV; in vec4 vMat;
uniform vec3 uEye; uniform vec3 uSun; uniform highp int uMode; uniform float uFog; uniform sampler2DArray uLiv;
uniform int uIndoor; uniform int uNL; uniform vec3 uLP[24]; uniform vec3 uLC[24];
uniform vec4 uCar; uniform vec4 uCarB; uniform vec4 uWheel[4];
uniform float uTime; uniform sampler2DShadow uShadow; uniform mat4 uSVP; uniform int uShadowOn; uniform int uDetail; uniform highp sampler2D uPanes;
uniform int uNight; uniform float uOvercast; uniform float uExpo; uniform vec3 uSunCol; uniform int uNS; uniform vec3 uSP[4]; uniform vec3 uSD[4]; uniform vec3 uSC[4];
out vec4 o;
const float PI = 3.14159265;
#define SUNRAD uSunCol
float gShadow = 1.0;
vec3 gEmit = vec3(0.0);
float h12(vec2 p){ vec3 q = fract(vec3(p.xyx) * 0.1031); q += dot(q, q.yzx + 33.33); return fract((q.x + q.y) * q.z); }
float h13(vec3 p){ p = fract(p * 0.1031); p += dot(p, p.zyx + 31.32); return fract((p.x + p.y) * p.z); }
float vn(vec2 p){ vec2 i = floor(p), f = fract(p), u = f * f * (3.0 - 2.0 * f);
  return mix(mix(h12(i), h12(i + vec2(1, 0)), u.x), mix(h12(i + vec2(0, 1)), h12(i + vec2(1, 1)), u.x), u.y); }
float fbm(vec2 p){ float s = 0.0, a = 0.5; for (int i = 0; i < 4; i++) { s += a * vn(p); p = p * 2.03 + 1.7; a *= 0.5; } return s; }
vec3 lin(vec3 c){ return pow(max(c, vec3(0.0)), vec3(2.2)); }
vec3 tone(vec3 x){ x *= 0.85 * uExpo; x = (x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14); return pow(clamp(x, 0.0, 1.0), vec3(1.0 / 2.2)); }
// fine detail fades out where it would be smaller than a pixel (no shimmer in the distance)
float dfade(vec2 q, float scale){ return clamp(1.5 - length(fwidth(q * scale)) * 1.2, 0.0, 1.0); }

// ---- the sky: deep blue overhead, pale at the horizon, warm round the sun; below the horizon the haze over the land
vec3 skyCol(vec3 d){
  float h = clamp(d.y, 0.0, 1.0), sd = max(dot(d, uSun), 0.0);
  if (uNight == 1) {
    // a clear night: deep blue overhead, the city's orange glow low on the horizon, a halo round the moon
    vec3 n = mix(vec3(0.03, 0.03, 0.04), vec3(0.003, 0.006, 0.018), pow(h, 0.4));
    n += vec3(0.07, 0.04, 0.022) * exp(-h * 9.0);
    n += vec3(0.06, 0.07, 0.09) * pow(sd, 24.0);
    if (d.y < 0.0) n = mix(n, vec3(0.025, 0.022, 0.024), smoothstep(0.0, -0.12, d.y));
    return n;
  }
  vec3 c = mix(vec3(0.5, 0.61, 0.78), vec3(0.09, 0.22, 0.56), pow(h, 0.5));
  c += vec3(1.0, 0.82, 0.58) * (pow(sd, 6.0) * 0.18 + pow(sd, 48.0) * 0.35) * (0.4 + 0.6 * (1.0 - h));
  if (d.y < 0.0) c = mix(c, vec3(0.34, 0.37, 0.4), smoothstep(0.0, -0.12, d.y));
  // a winter overcast: one even grey-white cloud deck, a little brighter where the sun is behind it, white haze below
  vec3 oc = mix(vec3(0.74, 0.76, 0.8), vec3(0.58, 0.61, 0.66), pow(h, 0.7)) + vec3(0.12, 0.11, 0.09) * pow(sd, 8.0);
  if (d.y < 0.0) oc = mix(oc, vec3(0.78, 0.8, 0.84), smoothstep(0.0, -0.12, d.y));
  return mix(c, oc, uOvercast);
}
// what a surface outdoors reflects: the sky above, the sunlit land below (blurred the rougher it is)
vec3 envSky(vec3 r, float rough){
  float k = 0.02 + rough * 0.45;
  vec3 ground = vec3(0.1, 0.11, 0.09) * (0.8 + 0.4 * max(uSun.y, 0.0));
  vec3 c = mix(ground, skyCol(vec3(r.x, max(r.y, 0.0), r.z)), smoothstep(-k, k, r.y));
  return mix(c, vec3(0.26, 0.3, 0.36), smoothstep(0.45, 1.0, rough));
}
// ---- the workshop, as seen in reflections: a box room with long light panels on the ceiling and windows high up the side walls
const vec3 RMIN = vec3(-9.0, 0.0, -8.0), RMAX = vec3(9.0, 4.6, 9.0);
float panels(vec2 h, float b){
  float fx = abs(abs(h.x) - 1.7), cz = clamp(floor(h.y / 3.2 + 0.5), -1.0, 1.0) * 3.2, fz = abs(h.y - cz);
  return (1.0 - smoothstep(0.13 - b, 0.13 + b, fx)) * (1.0 - smoothstep(0.78 - b, 0.78 + b, fz));
}
vec3 envRoom(vec3 p, vec3 r, float rough){
  vec3 rr = sign(r) * max(abs(r), vec3(1e-4));
  vec3 tf = max((RMIN - p) / rr, (RMAX - p) / rr);
  float t = max(min(min(tf.x, tf.y), tf.z), 0.0);
  vec3 h = p + r * t, c;
  float b = 0.015 + rough * rough * t * 0.5;
  if (tf.y <= tf.x && tf.y <= tf.z) {
    if (r.y > 0.0) {
      // the panels hang below the ceiling: find where the ray crosses their plane
      float tp = max((4.25 - p.y) / rr.y, 0.0), bp = 0.015 + rough * rough * tp * 0.5;
      float beams = 1.0 - 0.5 * (1.0 - smoothstep(0.05, 0.09 + b, abs(fract(h.z / 3.0) - 0.5) * 3.0));
      c = vec3(0.05, 0.05, 0.052) * beams + vec3(1.0, 0.96, 0.9) * 11.0 * panels((p + r * tp).xz, bp) / (1.0 + bp * 14.0);
    } else c = vec3(0.2, 0.195, 0.18) * (0.85 + 0.15 * vn(h.xz * 0.4));
  } else {
    c = h.y < 1.15 ? vec3(0.07, 0.08, 0.095) : vec3(0.32, 0.32, 0.3);
    if (tf.x < tf.z && h.y > 2.6 && h.y < 3.5 && abs(fract(h.z / 3.0 + 0.5) - 0.5) < 0.27) c = vec3(1.4, 1.55, 1.75) / (1.0 + b * 6.0);
    if (tf.z < tf.x && r.z > 0.0 && abs(h.x) < 2.6 && h.y < 3.3) c = vec3(0.16, 0.165, 0.17);   // the roller door
  }
  return mix(c, vec3(0.3, 0.295, 0.285), smoothstep(0.45, 1.0, rough));
}
vec3 env(vec3 p, vec3 r, float rough){ return uIndoor == 1 ? envRoom(p, r, rough) : envSky(r, rough); }
float ggx(float nh, float a){ float a2 = a * a, d = nh * nh * (a2 - 1.0) + 1.0; return a2 / (PI * d * d); }
float vis(float nv, float nl, float a){ float k = a * 0.5; return 0.25 / ((nv * (1.0 - k) + k) * (nl * (1.0 - k) + k)); }
// one light: diffuse, specular and the clear coat on top; size widens the highlight of a long light panel
vec3 light(vec3 N, vec3 Nb, vec3 V, vec3 L, vec3 alb, vec3 f0, float metal, float a, float cc, float size){
  vec3 H = normalize(L + V);
  float nl = max(dot(N, L), 0.0), nv = max(dot(N, V), 1e-3), vh = max(dot(V, H), 0.0);
  if (nl <= 0.0) return vec3(0.0);
  float ab = clamp(a + size, 0.002, 1.0);
  vec3 F = f0 + (1.0 - f0) * pow(1.0 - vh, 5.0);
  vec3 r = ((1.0 - F) * (1.0 - metal) * alb / PI + ggx(max(dot(Nb, H), 0.0), ab) * vis(nv, nl, ab) * F) * nl;
  if (cc > 0.0) {
    float ac = clamp(0.045 + size, 0.002, 1.0), Fc = (0.04 + 0.96 * pow(1.0 - vh, 5.0)) * cc;
    r = r * (1.0 - Fc) + vec3(ggx(max(dot(N, H), 0.0), ac) * vis(nv, nl, ac) * Fc * nl);
  }
  return r;
}
// the sun's shadow: a 3 x 3 filtered look-up in the shadow map, softened at its far edge
float shadowAt(vec3 P, vec3 N){
  if (uShadowOn == 0) return 1.0;
  vec4 s = uSVP * vec4(P + N * 0.05, 1.0);
  vec3 q = s.xyz * 0.5 + 0.5;
  if (q.x <= 0.0 || q.x >= 1.0 || q.y <= 0.0 || q.y >= 1.0 || q.z >= 1.0) return 1.0;
  float t = 1.0 / float(textureSize(uShadow, 0).x), sum = 0.0;
  for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++) sum += texture(uShadow, vec3(q.xy + vec2(float(i), float(j)) * t * 1.25, q.z - 0.00035));
  vec2 e = abs(q.xy - 0.5) * 2.0;
  return mix(sum / 9.0, 1.0, smoothstep(0.82, 1.0, max(e.x, e.y)));
}
vec3 shade(vec3 P, vec3 N, vec3 V, vec3 alb, float rough, float metal, float cc, float ao){
  float a = max(rough * rough, 0.002);
  // metallic flake in a clear-coated paint: tiny facets tilted every which way catch the light one by one
  vec3 Nb = N;
  // (faded out where a flake is smaller than a pixel, so it never turns into noise)
  if (cc > 0.5 && metal > 0.2) {
    vec3 cell = floor(P * 600.0); float fl = clamp(1.6 - length(fwidth(P * 600.0)) * 0.9, 0.0, 1.0);
    Nb = normalize(N + (vec3(h13(cell), h13(cell + 17.0), h13(cell + 41.0)) - 0.5) * 0.07 * fl);
  }
  vec3 f0 = mix(vec3(0.04), alb, metal), c = vec3(0.0);
  float nv = max(dot(N, V), 1e-3);
  if (uIndoor == 1) {
    for (int i = 0; i < 8; i++) {
      if (i >= uNL) break;
      vec3 d = uLP[i] - P; float d2 = dot(d, d), dl = sqrt(d2);
      c += light(N, Nb, V, d / dl, alb, f0, metal, a, cc, 0.22 / dl) * uLC[i] / (d2 + 0.3);
    }
    c += alb * (1.0 - metal) * mix(vec3(0.07, 0.068, 0.065), vec3(0.2, 0.2, 0.195), N.y * 0.5 + 0.5) * ao;
  } else {
    // the sun (as wide as the sun's disc, so a mirror-smooth panel still shows a small soft highlight), then the sky
    c += light(N, Nb, V, uSun, alb, f0, metal, a, cc, 0.012) * SUNRAD * gShadow;
    if (uNight == 1) {
      c += alb * (1.0 - metal) * mix(vec3(0.006, 0.006, 0.008), vec3(0.012, 0.014, 0.022), N.y * 0.5 + 0.5) * ao;
      // street lights, signs, shop windows: point lights that fade out where they stop mattering
      for (int i = 0; i < 24; i++) {
        if (i >= uNL) break;
        vec3 d = uLP[i] - P; float d2 = dot(d, d), dl = sqrt(d2);
        float win = clamp(1.0 - d2 / 900.0, 0.0, 1.0);
        c += light(N, Nb, V, d / dl, alb, f0, metal, a, cc, 0.04 / dl) * uLC[i] * (win * win / (d2 + 0.6));
      }
      // headlights: cones of light ahead of the cars
      for (int i = 0; i < 4; i++) {
        if (i >= uNS) break;
        vec3 d = uSP[i] - P; float d2 = dot(d, d), dl = sqrt(d2); vec3 L = d / dl;
        float cone = smoothstep(0.86, 0.97, dot(-L, uSD[i]));
        c += light(N, Nb, V, L, alb, f0, metal, a, cc, 0.02) * uSC[i] * cone / (d2 + 1.0);
      }
    } else c += alb * (1.0 - metal) * mix(vec3(0.15, 0.145, 0.13), vec3(0.3, 0.37, 0.48), N.y * 0.5 + 0.5) * ao;
  }
  vec3 R = reflect(-V, N);
  vec3 Fe = f0 + (max(vec3(1.0 - rough), f0) - f0) * pow(1.0 - nv, 5.0);
  c += env(P, R, rough) * Fe * ao * (metal > 0.5 ? 1.0 : 0.85);
  if (cc > 0.0) { float Fc = (0.04 + 0.96 * pow(1.0 - nv, 5.0)) * cc; c = c * (1.0 - Fc) + env(P, R, 0.04) * Fc * ao; }
  return c;
}
// distance haze outdoors, the colour of the sky towards the horizon in that direction
vec3 haze(vec3 c, vec3 P){
  if (uIndoor == 1) return c;
  vec3 d = P - uEye; float dist = length(d);
  float f = 1.0 - exp(-pow(dist / uFog * 1.7, 1.5));
  d /= max(dist, 1e-3);
  return mix(c, skyCol(normalize(vec3(d.x, max(d.y, 0.0) * 0.35 + 0.03, d.z))), f);
}
// soft shadow on the floor: the car's footprint and its four tyres
float contact(vec2 q){
  if (uCarB.w <= 0.0) return 1.0;
  vec2 d = q - uCar.xy; d = vec2(d.x * uCar.z + d.y * uCar.w, -d.x * uCar.w + d.y * uCar.z);
  vec2 e = abs(d) - uCarB.xy + 0.35; float sd = length(max(e, 0.0)) + min(max(e.x, e.y), 0.0) - 0.35;
  float s = mix(0.42, 1.0, smoothstep(-0.55, 0.75, sd));
  for (int i = 0; i < 4; i++) { vec2 w = q - uWheel[i].xy; s *= mix(0.3, 1.0, smoothstep(0.0, 1.0, length(w / uWheel[i].zw))); }
  return mix(1.0, s, uCarB.w);
}
// ---- the surfaces of the world, painted in detail: what the map is made of decides how it looks up close
void surface(int kind, inout vec3 alb, inout float rough, inout vec3 n, inout float ao, inout float metal){
  vec2 q = vPos.xz;
  if (kind == 2) {   // terrain: meadow grass, worn earth, layered rock on the steep ground
    float gw = clamp(vUV.x, 0.0, 1.0), rw = clamp(vUV.y, 0.0, 1.0);
    float f1 = fbm(q * 0.06), f2 = fbm(q * 0.55 + 3.1), fd = dfade(q, 6.0);
    float f3 = mix(0.5, vn(q * 6.0), fd);
    vec3 base = alb * (0.78 + 0.4 * f2) * (0.92 + 0.16 * f3);
    vec3 g = mix(lin(vec3(0.27, 0.38, 0.13)), lin(vec3(0.47, 0.46, 0.22)), smoothstep(0.35, 0.75, f1));
    g *= (0.75 + 0.45 * f2) * (0.9 + 0.2 * f3);
    float earth = smoothstep(0.66, 0.8, fbm(q * 0.21 + 9.0));
    g = mix(g, lin(vec3(0.42, 0.34, 0.24)) * (0.8 + 0.3 * f3), earth * 0.75);
    float strata = fbm(vec2(q.x * 0.35 + q.y * 0.35, vPos.y * 1.4));
    vec3 r = lin(vec3(0.55, 0.51, 0.45)) * (0.62 + 0.5 * strata) * (0.9 + 0.2 * f3);
    alb = mix(mix(base, g, gw * (1.0 - rw)), r, rw);
    rough = mix(0.96, 0.85, rw);
    if (uDetail == 1) { vec2 e = vec2(vn(q * 3.0 + 0.5) - vn(q * 3.0 - 0.5), vn(q.yx * 3.0 + 0.5) - vn(q.yx * 3.0 - 0.5)); n = normalize(n + vec3(e.x, 0.0, e.y) * 0.35 * dfade(q, 3.0)); }
  } else if (kind == 3 || kind == 6) {   // asphalt (a race track: darker, smoother, a rubbered-in line)
    float u = vUV.x, v = vUV.y, fd = dfade(q, 120.0);
    float agg = mix(0.5, h12(floor(q * 140.0)), fd), big = fbm(vec2(u * 0.35, v * 0.04)), mid = fbm(vec2(u, v) * 0.6 + 4.0);
    alb = lin(kind == 6 ? vec3(0.2, 0.2, 0.205) : vec3(0.25, 0.25, 0.255)) * (0.82 + 0.3 * big) * (0.9 + 0.2 * mid) * (0.86 + 0.28 * agg);
    float patchy = step(0.66, fbm(floor(vec2(u * 0.5, v * 0.12)) * 0.37 + 2.0));
    alb = mix(alb, alb * 0.62, patchy * 0.8);
    float cr = abs(fbm(vec2(u * 1.3, v * 0.35) + 13.0) - 0.5);
    float crack = (1.0 - smoothstep(0.004, 0.012 + fwidth(cr), cr)) * smoothstep(0.55, 0.7, fbm(vec2(u, v) * 0.15 + 5.0));
    alb *= 1.0 - crack * 0.6;
    float au = abs(u);
    float tracks = kind == 6 ? exp(-pow((u - 1.5) / 2.2, 2.0)) : exp(-pow((au - 0.95) / 0.35, 2.0)) + exp(-pow((au - 2.55) / 0.35, 2.0));
    float oil = kind == 6 ? 0.0 : exp(-pow((au - 1.75) / 0.25, 2.0)) * (0.5 + 0.5 * fbm(vec2(u, v * 0.3)));
    alb *= (1.0 - 0.14 * tracks) * (1.0 - 0.18 * oil);
    rough = 0.86 - 0.18 * tracks - 0.14 * oil - 0.08 * patchy;
    if (uDetail == 1) n = normalize(n + vec3(agg - 0.5, 0.0, h12(floor(q * 140.0) + 7.0) - 0.5) * 0.12 * fd);
  } else if (kind == 4) {  // cobbles: small basalt setts in rows, sand in the joints
    vec2 c = vUV.xy / 0.13; c.x += floor(c.y) * 0.5;
    vec2 cell = floor(c), f = fract(c) - 0.5;
    float stone = h12(cell), edge = max(abs(f.x), abs(f.y)), fw = fwidth(c.x) * 1.5;
    float joint = smoothstep(0.37 - fw, 0.46 + fw, edge);
    vec3 st = lin(vec3(0.34, 0.32, 0.3)) * (0.68 + 0.5 * stone) * (0.9 + 0.2 * vn(c * 3.0));
    alb = mix(st, lin(vec3(0.5, 0.45, 0.36)), joint);
    rough = mix(0.48, 0.95, joint);
    n = normalize(n + vec3(f.x, 0.0, f.y) * 0.55 * (1.0 - joint) * dfade(c, 1.0));
    ao *= 1.0 - joint * 0.4;
  } else if (kind == 5) {  // gravel
    float fd = dfade(q, 40.0);
    alb *= (0.75 + 0.5 * mix(0.5, h12(floor(q * 40.0)), fd)) * (0.85 + 0.3 * fbm(q * 0.5));
    rough = 0.95;
  } else if (kind == 7) {  // concrete
    alb *= (0.85 + 0.25 * fbm(vUV.xy * 0.8)) * (0.95 + 0.1 * vn(q * 25.0));
    rough = 0.88;
  } else if (kind == 8) {  // plaster: an uneven render, rain streaks under the eaves, damp at the foot, patches fallen off
    vec2 w = vUV.xy;
    float st = fbm(vec2(w.x * 1.6, w.y * 0.12) + 7.0);
    alb *= (0.88 + 0.2 * fbm(w * 1.3)) * (0.93 + 0.1 * vn(w * 12.0));
    alb *= 1.0 - 0.22 * smoothstep(0.45, 0.8, st) * smoothstep(1.0, 4.0, w.y);
    alb *= 1.0 - 0.3 * (1.0 - smoothstep(0.0, 1.2, w.y)) * (0.6 + 0.4 * fbm(w * 2.0));
    float flake = smoothstep(0.76, 0.8, fbm(w * 0.9 + 21.0));
    alb = mix(alb, alb * 0.8 + lin(vec3(0.6, 0.55, 0.47)) * 0.25 * (0.8 + 0.3 * vn(w * 8.0)), flake * 0.7);
    rough = 0.9;
  } else if (kind == 9) {  // terracotta roof: rows of curved tiles
    vec2 w = vec2(vUV.x / 0.21, vUV.y / 0.38);
    float row = floor(w.y), off = h12(vec2(row, 3.0)) * 0.5;
    float t = fract(w.x + off), wave = sin(t * 6.2832);
    alb *= (0.75 + 0.4 * h12(vec2(floor(w.x + off), row))) * (0.85 + 0.3 * fbm(vUV.xy * 0.6));
    alb *= 0.72 + 0.28 * smoothstep(0.0, 0.25, fract(w.y));
    alb = mix(alb, lin(vec3(0.35, 0.36, 0.26)), smoothstep(0.62, 0.8, fbm(vUV.xy * 0.5 + 4.0)) * 0.5);
    rough = 0.72;
    vec3 tx = cross(vec3(0.0, 1.0, 0.0), n); tx = length(tx) < 0.1 ? vec3(1.0, 0.0, 0.0) : normalize(tx);
    n = normalize(n + tx * wave * 0.35 * dfade(w, 1.0));
  } else if (kind == 10) { // window glass: dark, smooth, reflects the sky
    alb = lin(vec3(0.04, 0.05, 0.06)); rough = 0.03; metal = 0.0;
  } else if (kind == 11) { // leaves: clumps of foliage with gaps of shade between them, every leaf tilted its own way
    vec3 lp = vPos * 7.0;
    float clump = vn(lp.xz + lp.y * 1.7), leaf = vn(lp.xz * 3.1 - lp.yx * 2.3);
    alb *= (0.55 + 0.75 * clump) * (0.8 + 0.4 * leaf);
    ao *= 0.6 + 0.4 * clump;
    n = normalize(n + (vec3(vn(lp.xy), vn(lp.yz + 5.0), vn(lp.zx + 9.0)) - 0.5) * 1.1 * dfade(lp.xz, 1.0));
    rough = 0.75;
  } else if (kind == 12) { // bark: ridged along the trunk
    alb *= 0.65 + 0.55 * vn(vec2(atan(vNor.z, vNor.x) * 3.0, vPos.y * 5.0));
    rough = 0.95;
  } else if (kind == 13) { // stone
    alb *= (0.75 + 0.35 * fbm(vUV.xy * 1.5)) * (0.9 + 0.2 * vn(vUV.xy * 14.0));
    rough = 0.85;
  } else if (kind == 14) { // road paint, worn where the wheels run over it
    alb *= 0.9 + 0.1 * vn(q * 30.0);
    alb = mix(alb, lin(vec3(0.24)), smoothstep(0.55, 0.85, fbm(q * 2.0)) * 0.5);
    rough = 0.55;
  } else if (kind == 16) { // louvred shutter: angled slats in a frame, each catching the light along its top edge
    float y = vUV.y, edge = min(min(y, 1.35 - y), 0.0);
    float slat = fract(y / 0.075), fw = fwidth(y / 0.075) + 0.02;
    float lip = smoothstep(0.82 - fw, 0.9, slat);
    vec3 up = vec3(0.0, 1.0, 0.0);
    n = normalize(n + up * (slat - 0.5) * 1.2 * dfade(vec2(y / 0.075), 1.0));
    alb *= (0.8 + 0.25 * lip) * (0.9 + 0.15 * fbm(vPos.xz * 4.0 + y));
    ao *= 0.7 + 0.3 * slat + edge;
    rough = 0.6;
  } else if (kind == 17) { // a car park floor: concrete with painted bays along both sides of the aisle
    vec2 w = vUV.xy;
    alb *= (0.85 + 0.25 * fbm(w * 0.8)) * (0.95 + 0.1 * vn(q * 25.0));
    float bay = abs(fract(w.y / 12.0) - 0.5) > 0.1 ? 1.0 : 0.0;
    float stripe = (1.0 - smoothstep(0.05, 0.05 + fwidth(w.x) + 0.01, abs(fract(w.x / 2.5) - 0.5) * 2.5)) * bay;
    alb = mix(alb, lin(vec3(0.85, 0.85, 0.8)), stripe);
    rough = 0.8 - 0.25 * stripe;
  } else if (kind == 18 || kind == 19) {
    // facades: an office's curtain wall (glass panes between mullions, a spandrel at each floor) or an apartment block's
    // tiled wall with a sliding window in every bay: aluminium frames, a shadowed recess, curtains or a room behind the
    // glass, the sky mirrored in it; after dark, offices and flats with someone home are lit
    vec2 w = vUV.xy;
    vec2 cell = kind == 18 ? vec2(1.5, 3.6) : vec2(3.6, 2.9);
    vec2 id = floor(w / cell), f = fract(w / cell);
    float lit = h12(id * 1.37 + floor(vPos.xz / 50.0) * 7.0);
    vec4 box = kind == 18 ? vec4(0.035, 0.965, 0.25, 0.97) : vec4(0.28, 0.72, 0.3, 0.78);
    float inside = step(box.x, f.x) * step(f.x, box.y) * step(box.z, f.y) * step(f.y, box.w);
    if (w.y < 0.5) inside = 0.0;
    // distance in metres to the opening's edge: the frame is the outer 5 cm, a sash divides it down the middle
    float ex = min(f.x - box.x, box.y - f.x) * cell.x, ey = min(f.y - box.z, box.w - f.y) * cell.y;
    float frame = inside * (1.0 - step(0.05, min(ex, ey)));
    float sash = inside * (1.0 - step(0.025, abs(f.x - (box.x + box.y) * 0.5) * cell.x));
    float metalPart = max(frame, sash);
    vec3 wall = kind == 18 ? alb * 0.35 : alb * (0.9 + 0.1 * step(0.94, fract(w.x / 0.3)) + 0.1 * step(0.94, fract(w.y / 0.3)));
    // behind the glass: curtains drawn part way on some, a dim room on others, lighter towards the window's bottom
    float curt = h12(id + 7.7), across = (f.x - box.x) / (box.y - box.x);
    vec3 room = mix(vec3(0.02, 0.022, 0.025), vec3(0.06, 0.055, 0.05), (f.y - box.z) / (box.w - box.z));
    vec3 drape = mix(vec3(0.55, 0.5, 0.42), vec3(0.75, 0.75, 0.72), h12(id + 2.2)) * (0.85 + 0.15 * sin(across * 60.0));
    vec3 pane = curt > 0.45 && (across < 0.25 + 0.3 * curt || across > 1.0 - 0.2 * curt) ? lin(drape) * 0.6 : room;
    if (kind == 18) pane = lin(vec3(0.08, 0.12, 0.14));
    alb = mix(wall, pane, inside);
    alb = mix(alb, lin(vec3(0.62, 0.63, 0.64)), metalPart);
    rough = mix(mix(kind == 18 ? 0.45 : 0.8, 0.03, inside), 0.35, metalPart);
    metal = mix(mix(kind == 18 ? 0.6 : 0.0, 0.0, inside), 0.85, metalPart);
    // the recess: the lintel shades the top of the window, the wall round it is a little darker
    ao *= 1.0 - 0.35 * inside * smoothstep(0.5, 1.0, (f.y - box.z) / (box.w - box.z)) * (1.0 - metalPart);
    // a lit room is brightest under its ceiling light and falls off to the sill; curtains glow warm, offices a cool
    // fluorescent; how bright varies room to room, and most rooms at night are dark (exposure is high after dark)
    if (uNight == 1 && inside > 0.5 && metalPart < 0.5 && lit > (kind == 18 ? 0.55 : 0.62)) {
      float yIn = (f.y - box.z) / (box.w - box.z), xIn = abs(across - 0.5) * 2.0;
      vec3 tint = kind == 18 ? mix(vec3(0.55, 0.68, 0.78), vec3(0.8, 0.78, 0.68), h12(id + 5.3)) : (curt > 0.45 ? vec3(1.0, 0.62, 0.3) : vec3(0.92, 0.74, 0.5));
      float fall = (0.45 + 0.55 * yIn) * (1.0 - 0.35 * xIn * xIn);
      gEmit = tint * fall * (0.25 + 0.75 * h12(id + 3.1) * h12(id + 3.1)) * 0.2;
    }
  } else if (kind == 20) { // a rice paddy: rows of young rice standing in water that mirrors the sky
    float row = fract(vUV.x / 0.3);
    float rice = step(row, 0.32) * (0.7 + 0.3 * vn(vUV.xy * 9.0));
    alb = mix(lin(vec3(0.08, 0.1, 0.08)), lin(vec3(0.3, 0.52, 0.15)) * (0.8 + 0.3 * fbm(q * 0.5)), rice);
    rough = mix(0.06, 0.8, rice); metal = 0.0;
  } else if (kind == 15) { // painted or galvanised metal
    alb *= 0.9 + 0.15 * fbm(q * 3.0 + vPos.y);
  }
}
// ---- broken glass: the cracks of one pane, from its row in the pane table (see glassDamage in the script)
vec4 paneTex(int slot, int i){ return texelFetch(uPanes, ivec2(i, slot), 0); }
// how obliquely the glass is seen (0 head on, 1 edge on): a crack is a break right through the sheet, so seen at an angle
// its face shows as a silvery band as wide as the glass is thick
float gObl = 0.0;
float h1(float x){ return fract(sin(x * 127.1 + 31.7) * 43758.5453); }
float n1(float x){ float i = floor(x), f = fract(x); return mix(h1(i), h1(i + 1.0), f * f * (3.0 - 2.0 * f)); }
vec2 h22(vec2 p){ vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973)); q += dot(q, q.yzx + 33.33); return fract((q.xx + q.yz) * q.zy); }
// a crack: a sharp line about w wide; thinner than a pixel it fades rather than widens
float crackLine(float d, float w, float px){ float ww = max(w, px); return (1.0 - smoothstep(ww * 0.5, ww * 0.5 + px * 0.8, d)) * clamp(w / px * 1.6 + 0.25, 0.25, 1.0); }
// the exact distance to the nearest border between cells of a jittered grid, and that cell
vec3 voronoiEdge(vec2 x){
  vec2 n = floor(x), f = fract(x), mg = vec2(0.0), mr = vec2(0.0); float md = 8.0;
  for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) { vec2 g = vec2(float(i), float(j)), r = g + h22(n + g) - f; float d = dot(r, r); if (d < md) { md = d; mr = r; mg = g; } }
  md = 8.0;
  for (int j = -2; j <= 2; j++) for (int i = -2; i <= 2; i++) { vec2 g = mg + vec2(float(i), float(j)), r = g + h22(n + g) - f; if (dot(mr - r, mr - r) > 1e-5) md = min(md, dot(0.5 * (mr + r), normalize(r - mr))); }
  return vec3(md, n + mg);
}
// distance from p to the pane's outline (a convex polygon of up to 12 corners)
float paneEdge(int slot, int n, vec2 p){
  float d = 1e9;
  for (int i = 0; i < 12; i++) {
    if (i >= n) break;
    int j = i + 1 == n ? 0 : i + 1;
    vec4 t0 = paneTex(slot, 1 + i / 2), t1 = paneTex(slot, 1 + j / 2);
    vec2 a = i % 2 == 0 ? t0.xy : t0.zw, b = j % 2 == 0 ? t1.xy : t1.zw, e = b - a, q = p - a;
    d = min(d, length(q - e * clamp(dot(q, e) / max(dot(e, e), 1e-8), 0.0, 1.0)));
  }
  return d;
}
// Laminated: spider webs round each impact and stress cracks from the edges; the pane stays. Tempered: cracked right
// through into small cubes (crazed), then gone but for a ragged rim. Out: how much crack line and crushed white glass
// there is here, the normal of the little piece of glass this is (every piece tilted its own way); false: no glass here.
bool glassPane(int slot, vec2 p, inout float crack, inout float frost, inout vec3 nf){
  vec4 hd = paneTex(slot, 0);
  int st = int(hd.x + 0.5), ni = int(hd.y + 0.5), nh = int(hd.z + 0.5); float seed = hd.w;
  float px = max(length(fwidth(p)), 1e-5), rImp = 10.0;
  vec3 n0 = nf;
  for (int k = 0; k < 8; k++) {
    if (k >= ni) break;
    vec4 A = paneTex(slot, 7 + k * 2), Bk = paneTex(slot, 8 + k * 2);
    int kind = int(Bk.x + 0.5);
    vec2 d = p - A.xy; float r = length(d), sev = A.z, sd = A.w;
    if (kind == 1) {
      // a stress crack running in from the bent frame: one long wandering line that forks part way along
      vec2 dir = vec2(cos(Bk.y), sin(Bk.y)), nrm = vec2(-dir.y, dir.x);
      float t = dot(d, dir), L = Bk.z;
      if (t > -0.01 && t < L) {
        float lat = (n1(t * 9.0 + sd) - 0.5) * 0.06 + (n1(t * 60.0 + sd * 2.0) - 0.5) * 0.006;
        crack = max(crack, crackLine(abs(dot(d, nrm) - lat), 0.00045 + 0.0014 * gObl, px) * (1.0 - smoothstep(L * 0.8, L, t)));
        float tf = L * (0.3 + 0.3 * h1(sd)), br = (h1(sd + 2.0) > 0.5 ? 1.0 : -1.0) * (0.35 + 0.3 * h1(sd + 5.0));
        if (t > tf) {
          vec2 d2 = d - dir * tf - nrm * ((n1(tf * 9.0 + sd) - 0.5) * 0.06), dir2 = vec2(cos(Bk.y + br), sin(Bk.y + br));
          float t2 = dot(d2, dir2), lat2 = (n1(t2 * 11.0 + sd + 5.0) - 0.5) * 0.05;
          crack = max(crack, crackLine(abs(dot(d2, vec2(-dir2.y, dir2.x)) - lat2), 0.00032 + 0.0011 * gObl, px) * step(0.0, t2) * (1.0 - smoothstep((L - tf) * 0.45, (L - tf) * 0.7, t2)));
        }
      }
      continue;
    }
    bool temp = kind == 2;
    if (temp) rImp = min(rImp, r);
    // radial cracks: from the point of impact, each wandering its own way; on tempered glass they cross the whole pane
    float R = temp ? 3.0 : 0.1 + 0.75 * sev;
    if (r > R * 1.15) continue;
    float N = temp ? 12.0 : floor(8.0 + 14.0 * sev), sector = 6.2831853 / N;
    float ang = atan(d.y, d.x) + 3.14159265, idx = floor(ang / sector);
    for (int q = -1; q <= 1; q++) {
      float i = mod(idx + float(q) + N, N);
      float base = (i + 0.5 + (h1(i * 3.7 + sd) - 0.5) * 0.8) * sector;
      float lat = (n1(r * 12.0 + i * 5.3 + sd) - 0.5) * 0.025 + (n1(r * 90.0 + i * 1.3 + sd) - 0.5) * 0.004;
      float da = mod(ang - base - lat / max(r, 0.004) + 3.14159265, 6.2831853) - 3.14159265, dist = abs(da) * r;
      float L = R * (0.3 + 0.7 * h1(i * 1.9 + sd + 4.0)), fade = 1.0 - smoothstep(L * 0.75, L, r);
      float w = mix(0.0009, 0.0003, smoothstep(0.0, max(L, 0.05), r)) + (temp ? 0.0026 : 0.0018) * gObl * (0.5 + 0.5 * h1(i * 2.9 + sd));
      float c = crackLine(dist, w, px) * fade;
      // laminated glass is two sheets: the crack in the inner one runs just beside the outer one's
      if (!temp) c = max(c, crackLine(abs(dist - 0.0011), w * 0.6, px) * fade * 0.45 * step(0.03, r));
      crack = max(crack, c);
    }
    if (temp) continue;
    // rings: straight chords between neighbouring radials, closer together near the centre - a spider web
    float halfS = sector * 0.5, mid = (idx + 0.5) * sector;
    for (int j = 0; j < 6; j++) {
      float rj = 0.016 * pow(1.7, float(j)) * (0.8 + 0.5 * h1(idx * 7.1 + float(j) * 3.3 + sd));
      if (rj > R * 0.85) break;
      if (h1(idx * 2.3 + float(j) * 11.1 + sd) > 0.92 - 0.1 * float(j)) continue;
      float rc = rj * cos(halfS) / max(cos(ang - mid), 0.3);
      crack = max(crack, crackLine(abs(r - rc), 0.00035 + 0.0012 * gObl * h1(idx + float(j) * 1.3 + sd), px));
    }
    // every piece between the cracks is tilted its own way, more so near the centre: the reflections break up
    float ring = floor(log2(max(r, 0.009) / 0.016) / log2(1.7) + 1.0), fid = idx * 13.0 + ring * 7.0 + sd;
    nf = normalize(nf + (vec3(h1(fid), h1(fid + 1.7), h1(fid + 3.1)) - 0.5) * 0.07 * sev * (1.0 - smoothstep(0.0, R, r)));
    // the crushed bullseye: white powdered glass and a net of tiny cracks; the hardest blows punch a hole
    float rc0 = 0.008 + 0.03 * sev;
    frost = max(frost, (1.0 - smoothstep(rc0 * 0.6, rc0 * 1.5, r)) * (0.55 + 0.45 * vn(p * 900.0 + sd)));
    if (r < rc0 * 2.4) { vec3 vo = voronoiEdge(p * 380.0 + sd); crack = max(crack, crackLine(vo.x / 380.0, 0.00022, px) * (1.0 - smoothstep(rc0, rc0 * 2.4, r))); }
    if (sev > 0.99 && r < rc0 * 0.3) return false;
  }
  if (st >= 2) {
    // tempered glass crazed into small cubes: smaller where it broke
    float cs = mix(0.0055, 0.012, smoothstep(0.0, 0.35, rImp));
    vec3 vo = voronoiEdge(p / cs + seed);
    crack = max(crack, crackLine(vo.x * cs, 0.00028 + 0.0008 * gObl, px) * 0.95);
    frost = max(frost, 0.16);
    vec2 cid = vo.yz;
    nf = normalize(n0 + (vec3(h1(cid.x * 1.3 + cid.y * 7.1), h1(cid.x * 3.1 + cid.y * 1.7 + 2.0), h1(cid.x * 5.3 + cid.y * 2.9 + 4.0)) - 0.5) * 0.12);
    if (st == 3) {
      // fallen out: only whole pieces near the frame are left, so the rim's edge runs along the cracks
      vec2 centre = (cid + h22(cid) - seed) * cs;
      if (paneEdge(slot, nh, centre) > 0.004 + 0.024 * h1(cid.x * 1.7 + cid.y * 3.3 + seed)) return false;
      frost = max(frost, 0.32);
    }
  }
  return true;
}
// leaves and grass let sunlight through: lit from behind they glow
vec3 translucent(vec3 alb, vec3 v, vec3 n){
  float back = pow(clamp(dot(-v, uSun), 0.0, 1.0), 3.0) * 0.8 + 0.12 * max(dot(-n, uSun), 0.0);
  return alb * SUNRAD * back * gShadow * 0.5;
}
void main(){
  vec3 col = vCol.rgb; float a = vCol.a;
  if (vUV.z > -0.5) { vec4 t = texture(uLiv, vec3(vUV.xy, floor(vUV.z + 0.5))); col = mix(col, t.rgb, t.a); }   // livery decals
  vec3 v = normalize(uEye - vPos);
  if (uMode == 12) {
    // the sky: gradient, the sun's disc and glow, light high clouds drifting
    vec3 d = normalize(vPos - uEye), c = skyCol(d);
    float sd = dot(d, uSun);
    if (uNight == 1) {
      // the moon and the stars
      c += vec3(2.2, 2.3, 2.5) * smoothstep(0.99955, 0.99975, sd);
      vec2 sq = vec2(atan(d.z, d.x) * 300.0, d.y * 300.0);
      float st = h12(floor(sq)), tw = 0.7 + 0.3 * sin(uTime * 3.0 + st * 40.0);
      c += vec3(0.5) * step(0.9965, st) * smoothstep(0.05, 0.3, d.y) * tw;
      o = vec4(tone(c), 1.0); return;
    }
    c += vec3(40.0, 36.0, 30.0) * smoothstep(0.99985, 0.99995, sd) * (1.0 - uOvercast);   // no sun disc through the cloud
    if (d.y > 0.0) {
      vec2 cq = d.xz / (d.y + 0.12) * 1.6 + uTime * vec2(0.004, 0.002);
      float cl = smoothstep(0.52, 0.8, fbm(cq) * 0.7 + fbm(cq * 3.1) * 0.35) * smoothstep(0.0, 0.25, d.y);
      c = mix(c, vec3(1.15, 1.12, 1.08) * (0.75 + 0.35 * pow(max(sd, 0.0), 4.0)), cl * 0.8);
    }
    o = vec4(tone(c), 1.0); return;
  }
  if (uMode == 9) {
    // the sea: two sets of ripples drifting, the sky and the sun mirrored in them, blue-green depth underneath
    vec2 q = vPos.xz;
    vec2 g1 = vec2(vn(q * 0.35 + uTime * vec2(0.08, 0.05)) - 0.5, vn(q.yx * 0.35 - uTime * 0.06) - 0.5);
    vec2 g2 = vec2(vn(q * 1.7 + uTime * 0.21) - 0.5, vn(q.yx * 1.9 - uTime * 0.17) - 0.5);
    vec3 n = normalize(vec3(g1.x * 0.22 + g2.x * 0.1, 1.0, g1.y * 0.22 + g2.y * 0.1));
    float nv = max(dot(n, v), 0.0), F = 0.02 + 0.98 * pow(1.0 - nv, 5.0);
    gShadow = shadowAt(vPos, vec3(0.0, 1.0, 0.0));
    vec3 c = mix(lin(vec3(0.05, 0.2, 0.26)) * (0.35 + 0.65 * max(uSun.y, 0.0)), skyCol(reflect(-v, n)), F);
    c += SUNRAD * ggx(max(dot(n, normalize(uSun + v)), 0.0), 0.05) * F * 0.25 * gShadow;
    o = vec4(tone(haze(c, vPos)), mix(0.86, 1.0, F)); return;
  }
  if (uMode == 13) {
    // grass and shrubs
    vec3 n = normalize(vNor); if (dot(n, v) < 0.0) n = -n;
    vec3 alb = lin(col);
    gShadow = shadowAt(vPos, vec3(0.0, 1.0, 0.0));
    vec3 c = shade(vPos, n, v, alb, 0.85, 0.0, 0.0, 1.0) + translucent(alb, v, n);
    o = vec4(tone(haze(c, vPos)), 1.0); return;
  }
  if (uMode == 1) {
    // the test ground: a big asphalt pad with a painted 5 m survey grid, worn by tyres
    vec2 q = vPos.xz; vec2 gq = q / 5.0, g = abs(fract(gq - 0.5) - 0.5) * 5.0;
    // painted lines 8 cm wide: coverage of the pixel (thinner than a pixel far away: fainter, not wider), gone past 250 m
    float fw = length(fwidth(q)) + 1e-4, line = (1.0 - smoothstep(0.04 - fw * 0.5, 0.04 + fw * 0.5, min(g.x, g.y))) * clamp(0.08 / fw, 0.0, 1.0);
    line *= 1.0 - smoothstep(150.0, 250.0, distance(uEye, vPos));
    float fd = dfade(q, 140.0);
    vec3 alb = lin(vec3(0.27, 0.27, 0.275)) * (0.8 + 0.35 * fbm(q * 0.08)) * (0.9 + 0.2 * fbm(q * 0.9)) * (0.88 + 0.24 * mix(0.5, h12(floor(q * 140.0)), fd));
    alb = mix(alb, lin(vec3(0.82, 0.82, 0.8)) * (0.8 + 0.25 * fbm(q * 3.0)), line * smoothstep(0.3, 0.6, fbm(q * 1.7 + 2.0)) );
    float rough = 0.85 - 0.25 * line;
    gShadow = shadowAt(vPos, vec3(0.0, 1.0, 0.0));
    vec3 c = shade(vPos, vec3(0.0, 1.0, 0.0), v, alb, rough, 0.0, 0.0, 1.0);
    o = vec4(tone(haze(c, vPos)), 1.0); return;
  }
  if (uMode >= 3) {
    vec3 n = normalize(vNor); if (dot(n, v) < 0.0) n = -n;
    float rough = vMat.x, metal = vMat.y, cc = vMat.z, ao = vMat.w;
    vec3 alb = lin(col);
    if (uMode == 3) {
      // sealed concrete: cloudy trowel marks, fine aggregate, saw-cut joints every 4 m, worn oil stains, painted bay lines
      vec2 q = vPos.xz;
      float n1 = fbm(q * 0.33), n2 = fbm(q * 2.6 + 7.0), n3 = h12(floor(q * 260.0));
      alb = lin(vec3(0.43, 0.425, 0.405)) * (0.74 + 0.42 * n1) * (0.9 + 0.16 * n2) * (0.95 + 0.08 * n3);
      vec2 g = abs(fract(q / 4.0 + 0.5) - 0.5) * 4.0; float fw = fwidth(q.x) + 0.002;
      float joint = 1.0 - smoothstep(0.004, 0.004 + fw, min(g.x, g.y));
      float stain = smoothstep(0.6, 0.78, fbm(q * 0.45 + vec2(13.0, 5.0))) * (0.5 + 0.5 * n2);
      alb = mix(alb, alb * 0.38, stain * 0.75);
      // a yellow parking bay round the car and a hatched walkway in front of the bench, the paint worn through in places
      float wear = smoothstep(0.35, 0.6, fbm(q * 3.1 + 3.0));
      float bx = abs(abs(q.x) - 1.85), bz = abs(q.y + 0.2);
      float bay = (1.0 - smoothstep(0.05, 0.05 + fw, bx)) * step(bz, 3.6) + (1.0 - smoothstep(0.05, 0.05 + fw, abs(bz - 3.6))) * step(abs(q.x), 1.9);
      float hatch = step(q.y, -6.2) * step(-7.9, q.y) * step(abs(q.x), 8.6) * step(0.5, fract((q.x + q.y) * 1.4));
      alb = mix(alb, lin(vec3(0.85, 0.66, 0.1)), max(bay, hatch * 0.85) * wear);
      rough = mix(0.62, 0.28, stain) - n2 * 0.08; metal = 0.0; cc = 0.0;
      ao = contact(q) * (1.0 - joint * 0.6);
      // the floor near the walls collects dust and darkness
      ao *= 0.75 + 0.25 * smoothstep(0.0, 1.4, min(min(q.x + 9.0, 9.0 - q.x), min(q.y + 8.0, 9.0 - q.y)));
      vec3 c = shade(vPos, vec3(0.0, 1.0, 0.0), v, alb, rough, metal, cc, ao) * ao;
      o = vec4(tone(c), 1.0); return;
    }
    if (uMode == 5) {
      // painted concrete blocks: mortar joints along the wall, a slightly uneven paint film
      float along = abs(n.x) > abs(n.z) ? vPos.z : vPos.x;
      vec2 bq = vec2(along / 0.4 + floor(vPos.y / 0.2) * 0.5, vPos.y / 0.2);
      vec2 j = abs(fract(bq) - 0.5); float fw = fwidth(bq.y) * 1.5 + 0.02;
      float mortar = 1.0 - smoothstep(0.47 - fw, 0.5, max(j.x * 0.98, j.y));
      alb *= (0.9 + 0.1 * vn(bq * 3.0)) * (0.82 + 0.18 * mortar) * (0.92 + 0.08 * fbm(vPos.xy * 0.7 + vPos.zz));
      rough = 0.78;
    }
    int kind = vUV.z < -1.5 ? int(-vUV.z + 0.5) : 0;
    if (kind >= 2) surface(kind, alb, rough, n, ao, metal);
    if (uIndoor == 0) gShadow = shadowAt(vPos, normalize(vNor) * sign(dot(normalize(vNor), uSun) + 1e-4));
    vec3 c = shade(vPos, n, v, alb, rough, metal, cc, ao) + gEmit;
    // after dark the roads are damp: smoother, so the lights streak across them
    if (uNight == 1 && (kind == 3 || kind == 4)) c += shade(vPos, n, v, vec3(0.0), max(rough - 0.45, 0.12), 0.0, 0.0, ao) * 0.6;
    if (kind == 11) c += translucent(alb, v, n);
    if (a < 0.999) {
      // glass and lenses: a reflection on top, the tint and the view through underneath
      float crack = 0.0, frost = 0.0; vec3 nf = n;
      gObl = sqrt(max(0.0, 1.0 - dot(n, v) * dot(n, v)));
      if (vUV.z < -999.5 && !glassPane(int(-vUV.z - 999.5), vUV.xy, crack, frost, nf)) discard;
      float nv = max(dot(nf, v), 0.0), F = 0.04 + 0.96 * pow(1.0 - nv, 5.0);
      vec3 refl = env(vPos, reflect(-v, nf), 0.03) * F;
      for (int i = 0; i < 8; i++) { if (uIndoor == 0 || i >= uNL) break; vec3 L = normalize(uLP[i] - vPos); c += vec3(ggx(max(dot(nf, normalize(L + v)), 0.0), 0.06) * F * 0.08) * uLC[i] / dot(uLP[i] - vPos, uLP[i] - vPos); }
      if (uIndoor == 0) c += SUNRAD * ggx(max(dot(nf, normalize(uSun + v)), 0.0), 0.02) * F * 0.08 * gShadow;
      float A = clamp(a + F * (1.0 - a), 0.0, 1.0);
      vec3 gc = (refl + alb * a * 0.6 + c * a * 0.4) / max(A, 0.02);
      if (crack + frost > 0.001) {
        // the faces of the cracks and the crushed glass scatter the light that falls on them (sun, sky, street lights,
        // headlights) like a rough white surface; now and then one catches the sun just right and flashes
        vec3 white = shade(vPos, n, v, vec3(0.88, 0.9, 0.9), 0.45, 0.0, 0.0, 1.0);
        float glint = pow(max(dot(reflect(-v, normalize(nf + (n - nf) * 3.0)), uSun), 0.0), 220.0) * 5.0 * gShadow * (uIndoor == 1 ? 0.0 : 1.0);
        float k = clamp(crack * 0.9 + frost * 0.85, 0.0, 1.0);
        gc = mix(gc, white + SUNRAD * glint * crack, k);
        A = max(A, k);
      }
      o = vec4(tone(haze(gc, vPos)), A); return;
    }
    o = vec4(tone(haze(c, vPos)), 1.0); return;
  }
  if (uMode == 0) {     // lit, two-sided
    vec3 n = normalize(vNor); if (dot(n, v) < 0.0) n = -n;
    float d = max(dot(n, uSun), 0.0);
    float s = pow(max(dot(n, normalize(uSun + v)), 0.0), 60.0);
    float rim = pow(1.0 - max(dot(n, v), 0.0), 3.0);
    col = col * (0.36 + 0.78 * d) + vec3(0.55) * s + vec3(0.62, 0.69, 0.78) * rim * 0.16;
  }
  if (uIndoor == 1) { o = vec4(col, a); return; }
  float fog = clamp(distance(uEye, vPos) / uFog, 0.0, 1.0);
  o = vec4(mix(col, vec3(0.62, 0.69, 0.78), fog * fog), a);
}`));
gl.linkProgram(prog);
if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(prog));
gl.useProgram(prog);
const U = { vp: gl.getUniformLocation(prog, 'uVP'), eye: gl.getUniformLocation(prog, 'uEye'), sun: gl.getUniformLocation(prog, 'uSun'), mode: gl.getUniformLocation(prog, 'uMode'), fog: gl.getUniformLocation(prog, 'uFog'), liv: gl.getUniformLocation(prog, 'uLiv'),
  indoor: gl.getUniformLocation(prog, 'uIndoor'), nl: gl.getUniformLocation(prog, 'uNL'), lp: gl.getUniformLocation(prog, 'uLP'), lc: gl.getUniformLocation(prog, 'uLC'),
  car: gl.getUniformLocation(prog, 'uCar'), carB: gl.getUniformLocation(prog, 'uCarB'), wheel: gl.getUniformLocation(prog, 'uWheel'), mats: gl.getUniformLocation(prog, 'uMats'),
  time: gl.getUniformLocation(prog, 'uTime'), shadow: gl.getUniformLocation(prog, 'uShadow'), svp: gl.getUniformLocation(prog, 'uSVP'), shadowOn: gl.getUniformLocation(prog, 'uShadowOn'),
  detail: gl.getUniformLocation(prog, 'uDetail'), vegR: gl.getUniformLocation(prog, 'uVegR'), skyR: gl.getUniformLocation(prog, 'uSkyR'),
  night: gl.getUniformLocation(prog, 'uNight'), overcast: gl.getUniformLocation(prog, 'uOvercast'), expo: gl.getUniformLocation(prog, 'uExpo'), sunCol: gl.getUniformLocation(prog, 'uSunCol'),
  panes: gl.getUniformLocation(prog, 'uPanes'), ns: gl.getUniformLocation(prog, 'uNS'), sp: gl.getUniformLocation(prog, 'uSP'), sd: gl.getUniformLocation(prog, 'uSD'), sc: gl.getUniformLocation(prog, 'uSC') };
// meshes without texture coordinates read this constant: no livery
gl.vertexAttrib3f(3, 0, 0, -1);
// ... and material 0: rough plastic (see matId)
gl.vertexAttrib1f(4, 0);
gl.uniform1i(U.liv, 0);
gl.uniform1i(U.shadow, 1);
gl.uniform1i(U.panes, 2);

// ---------------------------------------------------------------- the sun's shadow map
// The scene seen from the sun into a depth texture round the player (snapped to whole texels so the edges do not
// crawl as the camera moves); every lit surface looks itself up in it. Size and reach follow the quality setting.
const depthProg = gl.createProgram();
gl.attachShader(depthProg, shader(gl.VERTEX_SHADER, `#version 300 es
layout(location=0) in vec3 aPos; uniform mat4 uLVP; void main(){ gl_Position = uLVP * vec4(aPos, 1.0); }`));
gl.attachShader(depthProg, shader(gl.FRAGMENT_SHADER, `#version 300 es
precision mediump float; out vec4 o; void main(){ o = vec4(1.0); }`));
gl.linkProgram(depthProg);
if (!gl.getProgramParameter(depthProg, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(depthProg));
const ULVP = gl.getUniformLocation(depthProg, 'uLVP');
const SHADOW = { size: 0, tex: null, fbo: null, mat: new Float32Array(16), dummy: null };
function shadowTarget(size) {
  if (SHADOW.size === size && SHADOW.tex) return;
  if (SHADOW.tex) { gl.deleteTexture(SHADOW.tex); gl.deleteFramebuffer(SHADOW.fbo); }
  SHADOW.size = size;
  const t = SHADOW.tex = gl.createTexture();
  gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, t);
  gl.texStorage2D(gl.TEXTURE_2D, 1, gl.DEPTH_COMPONENT24, size, size);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_COMPARE_FUNC, gl.LEQUAL);
  SHADOW.fbo = gl.createFramebuffer();
  gl.bindFramebuffer(gl.FRAMEBUFFER, SHADOW.fbo);
  gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.TEXTURE_2D, t, 0);
  gl.drawBuffers([gl.NONE]); gl.readBuffer(gl.NONE);
  gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  gl.activeTexture(gl.TEXTURE0);
}
// a 1 x 1 depth texture for when there is no shadow map (the sampler must always see a depth texture)
(() => {
  const t = SHADOW.dummy = gl.createTexture();
  gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, t);
  gl.texStorage2D(gl.TEXTURE_2D, 1, gl.DEPTH_COMPONENT24, 1, 1);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
  gl.activeTexture(gl.TEXTURE0);
})();
// orthographic view from the sun round a point, R metres either way, D metres deep each way
function sunMatrix(centre, R, D, size) {
  const f = [-SUN[0], -SUN[1], -SUN[2]], s0 = [f[2], 0, -f[0]], sl = Math.hypot(s0[0], s0[2]);
  const s = [s0[0] / sl, 0, s0[2] / sl], u = [f[1] * s[2] - f[2] * s[1], f[2] * s[0] - f[0] * s[2], f[0] * s[1] - f[1] * s[0]];
  const texel = 2 * R / size;
  const cs = Math.round((centre[0] * s[0] + centre[1] * s[1] + centre[2] * s[2]) / texel) * texel;
  const cu = Math.round((centre[0] * u[0] + centre[1] * u[1] + centre[2] * u[2]) / texel) * texel;
  const cf = centre[0] * f[0] + centre[1] * f[1] + centre[2] * f[2];
  const m = SHADOW.mat;
  m[0] = s[0] / R; m[4] = s[1] / R; m[8] = s[2] / R; m[12] = -cs / R;
  m[1] = u[0] / R; m[5] = u[1] / R; m[9] = u[2] / R; m[13] = -cu / R;
  m[2] = f[0] / D; m[6] = f[1] / D; m[10] = f[2] / D; m[14] = -cf / D;
  m[3] = 0; m[7] = 0; m[11] = 0; m[15] = 1;
  return m;
}
// the sky: a unit box round the eye (the vertex shader keeps it centred and pushes it out to the far distance)
const SKYBOX = (() => {
  const b = new Batch(true), q = (a, c, d, e) => b.quad(a, c, d, e, [1, 1, 1, 1]);
  const P = [[-1, -1, -1], [1, -1, -1], [1, 1, -1], [-1, 1, -1], [-1, -1, 1], [1, -1, 1], [1, 1, 1], [-1, 1, 1]];
  [[0, 1, 2, 3], [5, 4, 7, 6], [4, 0, 3, 7], [1, 5, 6, 2], [3, 2, 6, 7], [4, 5, 1, 0]].forEach(f => q(P[f[0]], P[f[1]], P[f[2]], P[f[3]]));
  return b;
});

// ---------------------------------------------------------------- livery textures: one layer per racing car
const LIV = { tex: null, layers: 0, canvas: document.createElement('canvas'), ctx: null, aniso: gl.getExtension('EXT_texture_filter_anisotropic') };
LIV.canvas.width = LIV.canvas.height = Livery.SIZE; LIV.ctx = LIV.canvas.getContext('2d');
function liveryTexture(layers) {
  if (LIV.tex && LIV.layers === layers) return;
  if (LIV.tex) gl.deleteTexture(LIV.tex);
  LIV.tex = gl.createTexture(); LIV.layers = layers;
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D_ARRAY, LIV.tex);
  gl.texStorage3D(gl.TEXTURE_2D_ARRAY, Math.log2(Livery.SIZE) + 1, gl.RGBA8, Livery.SIZE, Livery.SIZE, Math.max(1, layers));
  gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  if (LIV.aniso) gl.texParameterf(gl.TEXTURE_2D_ARRAY, LIV.aniso.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(8, gl.getParameter(LIV.aniso.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
}
// paints the livery of one car into its layer (mipmaps are rebuilt by the caller)
function paintLivery(b) {
  if (!b.vis || !b.livery || b.livLayer < 0) return;
  const l = b.livery;
  if (l.police) Livery.paintPolice(LIV.ctx, b.vis.liv, l.police, b.color);
  else Livery.paint(LIV.ctx, b.vis.liv, { team: l.team, name: l.name, num: l.num, sp1: l.sp1, sp2: l.sp2, design: l.design, c1: b.color, c2: l.c2 });
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D_ARRAY, LIV.tex);
  gl.texSubImage3D(gl.TEXTURE_2D_ARRAY, 0, 0, 0, b.livLayer, Livery.SIZE, Livery.SIZE, 1, gl.RGBA, gl.UNSIGNED_BYTE, LIV.canvas);
}
liveryTexture(1);
// an afternoon sun about 40° up: long enough shadows to model the shapes, warm light along the body panels
const DAY_SUN = norm([0.52, 0.6, -0.5]), MOON = norm([-0.35, 0.62, 0.55]);
let SUN = DAY_SUN;

// One growable vertex batch: position, normal, colour, livery texture coordinate and layer (layer -1 = no livery),
// and a surface material: an index into a small table of [roughness, metalness, clear coat, occlusion] (14 floats per vertex).
const VF = 14;
// surface materials [roughness, metalness, clear coat, occlusion], shared by everything that is drawn
const MT = {
  // plastic is index 0: also what meshes without a material attribute (the map) get
  plastic: [0.6, 0, 0, 1], rubber: [0.88, 0, 0, 1], tread: [0.94, 0, 0, 1], chrome: [0.07, 1, 0, 1], satin: [0.3, 0.9, 0, 1], alloy: [0.28, 0.9, 0.5, 1],
  painted: [0.42, 0.2, 0.4, 1], iron: [0.42, 1, 0, 1], gloss: [0.16, 0, 0.7, 1], glass: [0.03, 0, 1, 1], fabric: [0.95, 0, 0, 0.55], cabin: [0.62, 0, 0, 0.55],
  cavity: [0.9, 0, 0, 0.25], housing: [0.42, 0, 0, 0.55], core: [0.55, 0.6, 0, 0.35], mirror: [0.02, 1, 0, 1], wood: [0.72, 0, 0, 1], steel: [0.36, 1, 0, 1],
  under: [0.7, 0.3, 0, 0.45], enamel: [0.3, 0, 0.6, 1], card: [0.85, 0, 0, 1],
};
// the material table: every distinct material gets an index once; the table goes to the shader when it grows
const MAT_TABLE = new Float32Array(64 * 4), matIds = new Map();
let matCount = 0, matDirty = true;
function matId(m) {
  if (m.__id !== undefined) return m.__id;
  const key = m[0] + ',' + m[1] + ',' + m[2] + ',' + m[3];
  let id = matIds.get(key);
  if (id === undefined) { id = Math.min(63, matCount++); matIds.set(key, id); MAT_TABLE.set(m, id * 4); matDirty = true; }
  m.__id = id;
  return id;
}
matId(MT.plastic);
class Batch {
  get mt() { return this._mt; }
  set mt(m) { this._mt = m; this.mtId = m.__id !== undefined ? m.__id : matId(m); }
  constructor(isStatic) { this.d = new Float32Array(VF * 3 * 4096); this.n = 0; this.buf = gl.createBuffer(); this.vao = gl.createVertexArray(); this.mt = MT.plastic; this.isStatic = !!isStatic; this.up = false;
    gl.bindVertexArray(this.vao); gl.bindBuffer(gl.ARRAY_BUFFER, this.buf);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, VF * 4, 0);
    gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 3, gl.FLOAT, false, VF * 4, 12);
    gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 4, gl.FLOAT, false, VF * 4, 24);
    gl.enableVertexAttribArray(3); gl.vertexAttribPointer(3, 3, gl.FLOAT, false, VF * 4, 40);
    gl.enableVertexAttribArray(4); gl.vertexAttribPointer(4, 1, gl.FLOAT, false, VF * 4, 52); }
  reset() { this.n = 0; this.mt = MT.plastic; }
  grow() { const g = new Float32Array(this.d.length * 2); g.set(this.d); this.d = g; }
  w(x, y, z, nx, ny, nz, c, u, v, l) {
    if ((this.n + 1) * VF > this.d.length) this.grow();
    const d = this.d, o = this.n++ * VF;
    d[o] = x; d[o + 1] = y; d[o + 2] = z; d[o + 3] = nx; d[o + 4] = ny; d[o + 5] = nz; d[o + 6] = c[0]; d[o + 7] = c[1]; d[o + 8] = c[2]; d[o + 9] = c[3] === undefined ? 1 : c[3];
    d[o + 10] = u; d[o + 11] = v; d[o + 12] = l; d[o + 13] = this.mtId;
  }
  vert(p, nx, ny, nz, c) { this.w(p[0], p[1], p[2], nx, ny, nz, c, 0, 0, -1); }
  v3(x, y, z, nx, ny, nz, c) { this.w(x, y, z, nx, ny, nz, c, 0, 0, -1); }
  // a vertex with a livery texture coordinate
  v3t(x, y, z, nx, ny, nz, c, u, v, l) { this.w(x, y, z, nx, ny, nz, c, u, v, l); }
  tri(a, b, c, col) {
    const ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2], vx = c[0] - a[0], vy = c[1] - a[1], vz = c[2] - a[2];
    const nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
    this.vert(a, nx, ny, nz, col); this.vert(b, nx, ny, nz, col); this.vert(c, nx, ny, nz, col);
  }
  quad(a, b, c, d, col) { this.tri(a, b, c, col); this.tri(a, c, d, col); }
  line(a, b, col) { this.vert(a, 0, 1, 0, col); this.vert(b, 0, 1, 0, col); }
  // a quad with its own smooth normals given per corner (n0..n3)
  quadN(a, b, c, d, na, nb, nc, nd, col) {
    this.w(a[0], a[1], a[2], na[0], na[1], na[2], col, 0, 0, -1); this.w(b[0], b[1], b[2], nb[0], nb[1], nb[2], col, 0, 0, -1); this.w(c[0], c[1], c[2], nc[0], nc[1], nc[2], col, 0, 0, -1);
    this.w(a[0], a[1], a[2], na[0], na[1], na[2], col, 0, 0, -1); this.w(c[0], c[1], c[2], nc[0], nc[1], nc[2], col, 0, 0, -1); this.w(d[0], d[1], d[2], nd[0], nd[1], nd[2], col, 0, 0, -1);
  }
  draw(mode, prim) {
    if (!this.n) return;
    gl.bindVertexArray(this.vao); gl.bindBuffer(gl.ARRAY_BUFFER, this.buf);
    // a static batch (the workshop) is uploaded once; a dynamic one once a frame (the shadow pass and the picture share it)
    if (this.isStatic ? !this.up : this.upFrame !== FRAME) { gl.bufferData(gl.ARRAY_BUFFER, this.d.subarray(0, this.n * VF), this.isStatic ? gl.STATIC_DRAW : gl.DYNAMIC_DRAW); this.up = true; this.upFrame = FRAME; }
    if (mode >= 0) gl.uniform1i(U.mode, mode);
    gl.drawArrays(prim || gl.TRIANGLES, 0, this.n);
  }
}
let FRAME = 0;
// glass: the old physics-shell glass and smoke (legacy shading); carGlass: windows and lamp lenses (physically based)
const B = { ground: new Batch(), shadow: new Batch(), solid: new Batch(), unlit: new Batch(), glass: new Batch(), carGlass: new Batch(), lines: new Batch(), halo: new Batch() };

function box(batch, centre, half, axisZ, col) {
  const z = norm(axisZ), x = norm(cross([0, 1, 0], z)), y = [0, 1, 0];
  const c = (sx, sy, sz) => add(centre, add(add(mul(x, sx * half[0]), mul(y, sy * half[1])), mul(z, sz * half[2])));
  const f = [[-1, -1, -1], [1, -1, -1], [1, 1, -1], [-1, 1, -1], [-1, -1, 1], [1, -1, 1], [1, 1, 1], [-1, 1, 1]].map(v => c(v[0], v[1], v[2]));
  [[0, 1, 2, 3], [5, 4, 7, 6], [4, 0, 3, 7], [1, 5, 6, 2], [3, 2, 6, 7], [4, 5, 1, 0]].forEach(q => batch.quad(f[q[0]], f[q[1]], f[q[2]], f[q[3]], col));
}
function cylinder(batch, centre, axis, u, radius, halfWidth, seg, colSide, colCapA, colCapB) {
  const v = cross(axis, u);
  const a = mul(axis, halfWidth);
  let prev = null;
  for (let i = 0; i <= seg; i++) {
    const t = i / seg * Math.PI * 2, r = add(mul(u, Math.cos(t) * radius), mul(v, Math.sin(t) * radius));
    const p0 = add(sub(centre, a), r), p1 = add(add(centre, a), r);
    if (prev) {
      batch.quad(prev[0], p0, p1, prev[1], colSide);
      const cap = i % 2 ? colCapA : colCapB;
      batch.tri(sub(centre, a), prev[0], p0, cap); batch.tri(add(centre, a), p1, prev[1], cap);
    }
    prev = [p0, p1];
  }
}


// ---------------------------------------------------------------- wheels and tyres
// what the server says about a tyre: flags (1 flat, 2 wheel torn off, 4 rubber gone, 8 rim collapsed), then air + structure, or the rim's state
function tyreState(flags, t) {
  flags |= 0;
  const gone = (flags & 4) !== 0, broken = (flags & 8) !== 0;
  if (gone) return { gone, broken, pressure: 0, health: 0, rim: Math.max(0, -t) };
  const hp = Math.floor(t / 10);
  return { gone, broken, pressure: Math.max(0, Math.min(1, t - hp * 10)), health: Math.max(0, Math.min(1, hp / 100)), rim: 1 };
}
// a tyre's cross-section, inside edge to inside edge: (radius as a share of the way from rim to tread, axial position as a share of half the width,
// and what that band is: 0 sidewall, 1 tread, 2 groove floor, 3 shoulder block)
const PROFILE_SLICK = [[0, -0.9, 0], [0.12, -0.97, 0], [0.55, -1, 0], [0.92, -0.97, 0], [1, -0.84, 1], [1, 0.84, 1], [0.92, 0.97, 0], [0.55, 1, 0], [0.12, 0.97, 0], [0, 0.9, 0]];   // a stock-car slick: square shoulders, tall straight sidewalls
// a road tyre: rounded shoulders with tread blocks, four circumferential grooves, a rim protector ridge near the bead
const PROFILE_ROAD = [[0, -0.84, 0], [0.1, -0.95, 0], [0.16, -0.99, 0], [0.5, -1, 0], [0.82, -0.95, 0], [0.94, -0.84, 3], [0.995, -0.68, 3], [1, -0.56, 1],
  [0.965, -0.53, 2], [0.965, -0.45, 2], [1, -0.42, 1], [1, -0.2, 1], [0.965, -0.17, 2], [0.965, -0.09, 2], [1, -0.06, 1], [1, 0.06, 1], [0.965, 0.09, 2], [0.965, 0.17, 2], [1, 0.2, 1],
  [1, 0.42, 1], [0.965, 0.45, 2], [0.965, 0.53, 2], [1, 0.56, 1], [0.995, 0.68, 3], [0.94, 0.84, 3], [0.82, 0.95, 0], [0.5, 1, 0], [0.16, 0.99, 0], [0.1, 0.95, 0], [0, 0.84, 0]];
// one grid of points drawn with smooth normals from its own neighbours (rows wrap round the wheel)
function gridSmooth(batch, g, colAt, flatRows) {
  const rows = g.length - 1, cols = g[0].length;
  const nrm = (i, j) => {
    const a = g[(i + 1) % rows][j], b = g[(i - 1 + rows) % rows][j], c = g[i][Math.min(cols - 1, j + 1)], d = g[i][Math.max(0, j - 1)];
    return norm(cross(sub(a, b), sub(c, d)));
  };
  const N = g.map((r, i) => r.map((p, j) => nrm(i % rows, j)));
  for (let i = 0; i < rows; i++) for (let j = 0; j + 1 < cols; j++) {
    const col = colAt(i, j);
    if (flatRows && flatRows(i, j)) batch.quad(g[i][j], g[i + 1][j], g[i + 1][j + 1], g[i][j + 1], col);
    else batch.quadN(g[i][j], g[i + 1][j], g[i + 1][j + 1], g[i][j + 1], N[i][j], N[i + 1][j], N[i + 1][j + 1], N[i][j + 1], col);
  }
}
// a block standing on the face of a wheel: from radius r0 to r1 between angles, axial from z0 to z1 (spokes, caliper)
function wheelBlock(batch, centre, axis, dirAt, a0, a1, r0, r1, z0, z1, z0out, z1out, col) {
  const P = (a, r, z) => add(add(centre, mul(dirAt(a), r)), mul(axis, z));
  const f = [P(a0, r0, z1), P(a1, r0, z1), P(a1, r1, z1out), P(a0, r1, z1out)], k = [P(a0, r0, z0), P(a1, r0, z0), P(a1, r1, z0out), P(a0, r1, z0out)];
  batch.quad(f[0], f[1], f[2], f[3], col);                                  // outer face
  batch.quad(k[0], f[0], f[3], k[3], col); batch.quad(f[1], k[1], k[2], f[2], col);   // sides
  batch.quad(k[0], k[1], f[1], f[0], col); batch.quad(f[3], f[2], k[2], k[3], col);   // ends
}
// ---------------------------------------------------------------- engines
// Each car's own engine, laid out inside the box its eight physics nodes span (x across, y up, z along the car):
// the block, the head(s) and cam covers, intake and exhaust, a turbo where it has one.
function drawEngine(b, e) {
  const o = lerp3(lerp3(e[0], e[7], 0.5), lerp3(e[1], e[6], 0.5), 0.5);
  const X = sub(e[1], e[0]), Y = sub(e[2], e[0]), Z = sub(e[4], e[0]);
  const hx = len(X) / 2, hy = len(Y) / 2, hz = len(Z) / 2, ax = norm(X), ay = norm(Y), az = norm(Z);
  // in the engine's own frame: x across the car, y up, z forward (-1 is the bulkhead end), in its half sizes
  const at = (x, y, z) => add(o, add(add(mul(ax, x * hx), mul(ay, y * hy)), mul(az, z * hz)));
  const part = (x, y, z, sx, sy, sz, col, mt) => { B.solid.mt = mt; obox(B.solid, at(x, y, z), ax, ay, az, [sx * hx, sy * hy, sz * hz], col); };
  const pipe = (p0, p1, r, col, mt, seg) => { B.solid.mt = mt; const a = at(p0[0], p0[1], p0[2]), c = at(p1[0], p1[1], p1[2]); const d = sub(c, a), l = len(d); if (l < 1e-3) return; const dir = mul(d, 1 / l); let u = cross(dir, ay); u = len(u) < 0.1 ? ax : norm(u); cylinder(B.solid, lerp3(a, c, 0.5), dir, u, r, l / 2, seg || 8, col, col, col); };
  const iron = [0.3, 0.3, 0.32, 1], alu = [0.62, 0.63, 0.65, 1], black = [0.06, 0.06, 0.065, 1], red = [0.55, 0.06, 0.05, 1], rust = [0.45, 0.3, 0.22, 1], rubber = [0.04, 0.04, 0.04, 1];
  const L = b.engineLayout || 'i4';
  // rubber engine mounts: under the sides of an engine set along the car, under the ends of one set across it
  const mounts = across => {
    for (const s of [-1, 1]) across ? part(s * 1.02, -0.55, -0.2, 0.08, 0.14, 0.16, rubber, MT.plastic) : part(s * 1.02, -0.6, 0.35, 0.1, 0.12, 0.14, rubber, MT.plastic);
  };
  // the gearbox's bell housing: behind an engine set along the car, on the left end of a transverse one
  const bell = across => across ? part(-1.14, -0.38, -0.05, 0.16, 0.5, 0.58, alu, MT.satin) : part(0, -0.45, -1.1, 0.55, 0.5, 0.1, alu, MT.satin);

  if (L === 'i3' || L === 'i4' || L === 'i5') {
    // a transverse engine for front-wheel drive: the cylinders in a row across the car, the intake behind it,
    // the exhaust manifold and its heat shield facing the radiator, the timing belt on the right end
    const n = L === 'i3' ? 3 : L === 'i5' ? 5 : 4;
    const cover = L === 'i3' ? [0.2, 0.21, 0.23, 1] : L === 'i5' ? [0.7, 0.7, 0.72, 1] : [0.08, 0.08, 0.09, 1];
    part(0, -0.35, 0, 0.92, 0.62, 0.62, iron, MT.steel);
    part(0, 0.38, 0.02, 0.9, 0.16, 0.5, alu, MT.satin);
    part(0, 0.64, 0.02, 0.84, 0.12, 0.42, cover, L === 'i5' ? MT.satin : MT.gloss);
    for (let k = 0; k < n; k++) {
      const x = -0.72 + 1.44 * (n === 1 ? 0.5 : k / (n - 1));
      part(x, 0.8, 0.02, 0.07, 0.05, 0.1, black, MT.gloss);                                  // coil on each plug
      pipe([x, 0.15, -0.6], [x, 0.3, -0.92], 0.024, black, MT.plastic);                       // intake runners
      pipe([x, 0.05, 0.6], [0, -0.35, 0.92], 0.022, rust, MT.iron);                            // exhaust manifold
    }
    part(0, 0.3, -1.0, 0.8, 0.2, 0.08, black, MT.plastic);                                    // intake plenum
    part(0, -0.05, 0.95, 0.7, 0.3, 0.04, alu, MT.satin);                                      // heat shield
    part(1.02, 0.0, 0.0, 0.05, 0.6, 0.55, black, MT.plastic);                                // timing belt cover
    pipe([0.75, -0.25, 0.85], [0.75, -0.25, 1.05], 0.06, alu, MT.satin, 12);                  // alternator
    if (L === 'i5') part(0.1, 0.66, 0.25, 0.25, 0.02, 0.06, red, MT.enamel);                  // the badge on a five's cover
    bell(true); mounts(true);
  } else if (L === 'i6t' || L === 'i4t') {
    // a straight engine along the car: tall narrow block, the head and a long cam cover with a coil pack per cylinder,
    // the intake plenum and its runners on one side, the exhaust manifold and the turbo on the other
    const n = L === 'i6t' ? 6 : 4;
    part(0, -0.35, 0, 0.62, 0.62, 0.95, iron, MT.steel);
    part(0, 0.42, 0, 0.5, 0.16, 0.92, alu, MT.satin);
    part(0, 0.72, 0, 0.42, 0.14, 0.86, L === 'i6t' ? [0.12, 0.12, 0.13, 1] : red, MT.enamel);
    for (let k = 0; k < n; k++) part(0, 0.9, -0.75 + 1.5 * k / (n - 1), 0.1, 0.06, 0.06, black, MT.gloss);
    part(-0.88, 0.35, 0, 0.14, 0.32, 0.8, alu, MT.satin);
    for (let k = 0; k < n; k++) pipe([-0.75, 0.25, -0.75 + 1.5 * k / (n - 1)], [-0.45, 0.35, -0.75 + 1.5 * k / (n - 1)], 0.022, alu, MT.satin);
    for (let k = 0; k < n; k++) pipe([0.5, 0.15, -0.75 + 1.5 * k / (n - 1)], [0.82, -0.05, 0.6], 0.02, rust, MT.iron);
    pipe([0.82, -0.2, 0.75], [0.82, 0.2, 0.75], 0.07, [0.55, 0.52, 0.48, 1], MT.iron, 12);        // the turbo
    pipe([0.82, 0.2, 0.75], [-0.88, 0.5, 0.92], 0.03, alu, MT.satin);                                // charge pipe
    part(0, -0.2, 0.98, 0.5, 0.45, 0.04, black, MT.plastic);                                         // timing belt cover
    bell(false); mounts(false);
  } else if (L === 'b4t') {
    // a flat four: a low wide crankcase, the cylinder heads out at either side, the intake on top and the intercooler over it
    part(0, -0.45, 0, 0.5, 0.45, 0.9, iron, MT.steel);
    for (const sx of [-1, 1]) { part(sx * 0.78, -0.35, 0, 0.2, 0.42, 0.85, alu, MT.satin); part(sx * 0.95, -0.35, 0, 0.05, 0.36, 0.8, red, MT.enamel); }
    part(0, 0.15, 0, 0.42, 0.18, 0.7, alu, MT.satin);
    part(0, 0.68, 0.05, 0.62, 0.16, 0.5, [0.35, 0.36, 0.38, 1], MT.core);                             // the top-mount intercooler
    pipe([0.6, 0.0, 0.85], [0.6, 0.5, 0.85], 0.07, [0.55, 0.52, 0.48, 1], MT.iron, 12);
    bell(false); mounts(false);
  } else if (L === 'd6') {
    // a truck's diesel straight six: a tall iron block and head, a long grey rocker cover with the injector lines on
    // top, the injection pump low on the left, the turbo and its big pipe on the right, a spin-on oil filter
    part(0, -0.3, 0, 0.66, 0.68, 0.96, [0.24, 0.27, 0.3, 1], MT.steel);
    part(0, 0.46, 0, 0.56, 0.16, 0.94, [0.24, 0.27, 0.3, 1], MT.steel);
    part(0, 0.74, 0, 0.46, 0.12, 0.9, [0.5, 0.52, 0.55, 1], MT.satin);
    part(-0.86, -0.05, 0.2, 0.18, 0.3, 0.55, [0.2, 0.22, 0.25, 1], MT.steel);                          // injection pump
    for (let k = 0; k < 6; k++) { const z = -0.8 + 1.6 * k / 5; pipe([-0.75, 0.2, 0.2 + 0.05 * k], [-0.2, 0.86, z], 0.008, [0.75, 0.76, 0.78, 1], MT.chrome); part(-0.2, 0.86, z, 0.05, 0.04, 0.04, black, MT.steel); }
    for (let k = 0; k < 6; k++) pipe([0.6, 0.2, -0.8 + 1.6 * k / 5], [0.9, -0.05, -0.1], 0.026, rust, MT.iron);
    pipe([0.9, -0.3, -0.1], [0.9, 0.25, -0.1], 0.09, [0.55, 0.52, 0.48, 1], MT.iron, 12);               // the turbo
    pipe([0.9, 0.25, -0.1], [0.9, 0.5, 0.95], 0.05, black, MT.plastic, 10);                            // its intake hose
    pipe([-0.75, -0.6, -0.5], [-0.95, -0.6, -0.5], 0.06, [0.12, 0.25, 0.55, 1], MT.enamel, 12);          // oil filter
    bell(false); mounts(false);
  } else if (L === 'v8' || L === 'v6' || L === 'v8c' || L === 'v8q' || L === 'v8r') {
    // a V: the block with two banks leaning out, a valve cover on each, the intake between them; each kind its own top
    const n = L === 'v6' ? 3 : 4;
    const coverCol = L === 'v8c' ? [0.12, 0.25, 0.55, 1] : L === 'v8r' ? [0.62, 0.05, 0.04, 1] : L === 'v8q' ? [0.55, 0.56, 0.58, 1] : black;
    part(0, -0.45, 0, 0.62, 0.5, 0.9, L === 'v8c' ? [0.12, 0.25, 0.55, 1] : iron, L === 'v8c' ? MT.painted : MT.steel);
    for (const sx of [-1, 1]) {
      B.solid.mt = L === 'v8q' ? MT.satin : MT.enamel;
      const lean = norm(add(mul(ax, sx * 0.62), mul(ay, 0.78)));
      obox(B.solid, at(sx * 0.55, 0.25, 0), norm(cross(lean, az)), lean, az, [0.16 * hx, 0.32 * hy, 0.85 * hz], coverCol);
      if (L === 'v8r') {
        // racing: open tube headers sweeping out and down past the frame rails
        for (let k = 0; k < n; k++) pipe([sx * 0.75, -0.05, -0.7 + 1.4 * k / (n - 1)], [sx * 1.15, -0.7, -0.6 + 1.2 * k / (n - 1)], 0.022, [0.72, 0.68, 0.6, 1], MT.chrome);
      } else for (let k = 0; k < n; k++) pipe([sx * 0.75, 0.0, -0.7 + 1.4 * k / (n - 1)], [sx * 1.0, -0.4, 0.2], 0.022, rust, MT.iron);
      if (L === 'v8q') for (let k = 0; k < n; k++) part(sx * 0.5, 0.62, -0.6 + 1.2 * k / (n - 1), 0.05, 0.05, 0.06, black, MT.gloss);   // coil packs
    }
    if (L === 'v8c') {
      // a four-barrel carburettor under a round chrome air cleaner
      part(0, 0.42, 0, 0.3, 0.16, 0.3, alu, MT.satin);
      pipe([0, 0.62, 0], [0, 0.78, 0], 0.32 * Math.min(hx, hz) * 1.6, [0.75, 0.76, 0.78, 1], MT.chrome, 20);
    } else if (L === 'v8q') {
      // two long intake plenums, one over each bank's runners, with the throttle body at the front
      for (const sx of [-1, 1]) part(sx * 0.22, 0.48, -0.05, 0.13, 0.14, 0.78, alu, MT.satin);
      pipe([0, 0.48, 0.85], [0, 0.48, 1.05], 0.05, black, MT.plastic, 12);
    } else if (L === 'v8r') {
      // a racing engine: a big carburettor under an open air box, the dry-sump oil tank on the right, no fan
      part(0, 0.45, 0, 0.32, 0.12, 0.32, alu, MT.satin);
      part(0, 0.72, 0.05, 0.45, 0.14, 0.5, black, MT.plastic);
      pipe([0.95, -0.3, -0.75], [0.95, 0.45, -0.75], 0.07, [0.75, 0.76, 0.78, 1], MT.chrome, 14);
    } else {
      part(0, 0.42, 0, 0.32, 0.2, 0.8, alu, MT.satin);
    }
    part(0, -0.2, 0.98, 0.5, 0.5, 0.04, black, MT.plastic);                                           // timing cover
    if (L !== 'v8r') pipe([0, -0.1, 1.02], [0, -0.1, 1.12], 0.3 * Math.min(hx, hy) * 2, [0.1, 0.1, 0.11, 1], MT.plastic, 14);   // fan / pulley
    bell(false); mounts(false);
  } else {
    part(0, -0.35, 0, 0.9, 0.6, 0.6, iron, MT.steel);
    part(0, 0.4, 0.05, 0.85, 0.16, 0.48, alu, MT.satin);
    bell(true); mounts(true);
  }
  B.solid.mt = MT.plastic;
}

// caliper at the trailing top of the brake disc, fixed to the upright (it does not turn with the wheel)
function drawCaliper(b, w, centre, axis, uFixed, cf) {
  if (b.racing || b.rimStyle === 'steel') return;
  const hw = (w.w || 0.2) * 0.5, rim = w.rim || w.r * 0.6, dz = -hw * 0.25, dOut = rim * 0.8, th = 0.014;
  const vF = cross(axis, uFixed), want = norm(add(mul(cf.f, -0.75), mul(cf.up, 0.66)));
  const ca = Math.atan2(dot(want, vF), dot(want, uFixed));
  const dirF = a => add(mul(uFixed, Math.cos(a)), mul(vF, Math.sin(a)));
  B.solid.mt = MT.enamel;
  const cc = CALIPER[b.car] || [0.16, 0.16, 0.17, 1];
  for (let k = 0; k < 3; k++) {
    const a0 = ca - 0.42 + k * 0.28, a1 = a0 + 0.28;
    wheelBlock(B.solid, centre, axis, dirF, a0, a1, dOut - 0.045, dOut + 0.022, dz - th - 0.02, dz + th + 0.026, dz - th - 0.02, dz + th + 0.02, cc);
  }
  B.solid.mt = MT.plastic;
}
// An undamaged wheel never changes shape: it is built once in its own frame (x, y across the face, z out along the axle)
// and only turned and moved into place each frame. A damaged tyre (losing air, torn, gone, a bent rim) is built afresh.
const wheelCache = new Map();
function drawWheelFast(b, w, centre, axis, u, t, index, uFixed, cf, seg) {
  if (t.gone || t.broken || t.pressure < 0.995 || t.health < 0.5) { drawWheel(b, w, centre, axis, u, t, index, uFixed, cf, seg); return; }
  const key = b.car + '|' + w.r + '|' + w.rim + '|' + w.w + '|' + seg + '|' + b.rimStyle + '|' + (b.rimColor || '');
  let rec = wheelCache.get(key);
  if (!rec) {
    rec = Object.create(Batch.prototype); rec.d = new Float32Array(VF * 3 * 4096); rec.n = 0; rec.mt = MT.plastic;
    const keep = B.solid; B.solid = rec;
    try { drawWheel(b, w, [0, 0, 0], [0, 0, 1], [1, 0, 0], t, index, null, null, seg); } finally { B.solid = keep; }
    rec.d = rec.d.slice(0, rec.n * VF);
    wheelCache.set(key, rec);
  }
  const v = cross(axis, u), out = B.solid, n = rec.n, src = rec.d;
  while ((out.n + n) * VF > out.d.length) out.grow();
  const d = out.d;
  const cx = centre[0], cy = centre[1], cz = centre[2], ux = u[0], uy = u[1], uz = u[2], vx = v[0], vy = v[1], vz = v[2], ax = axis[0], ay = axis[1], az = axis[2];
  let o = out.n * VF;
  for (let i = 0, s = 0; i < n; i++, s += VF, o += VF) {
    const x = src[s], y = src[s + 1], z = src[s + 2], nx = src[s + 3], ny = src[s + 4], nz = src[s + 5];
    d[o] = cx + ux * x + vx * y + ax * z; d[o + 1] = cy + uy * x + vy * y + ay * z; d[o + 2] = cz + uz * x + vz * y + az * z;
    d[o + 3] = ux * nx + vx * ny + ax * nz; d[o + 4] = uy * nx + vy * ny + ay * nz; d[o + 5] = uz * nx + vz * ny + az * nz;
    for (let k = 6; k < VF; k++) d[o + k] = src[s + k];
  }
  out.n += n;
  if (cf && uFixed) drawCaliper(b, w, centre, axis, uFixed, cf);
}
const CALIPER = { brick: [0.2, 0.2, 0.21, 1], jdm_sedan: [0.12, 0.25, 0.55, 1], jdm_coupe: [0.8, 0.08, 0.05, 1], jdm_wagon: [0.85, 0.65, 0.1, 1], coupe: [0.75, 0.06, 0.05, 1], boomer: [0.12, 0.2, 0.42, 1], stock_modern: [0.85, 0.65, 0.1, 1], stock_2008: [0.12, 0.12, 0.13, 1] };
function drawWheel(b, w, centre, axis, u, t, index, uFixed, cf, seg) {
  const racing = !!b.racing, hw = (w.w || 0.2) * 0.5, R = w.r, rim = w.rim || R * 0.6;
  const v = cross(axis, u);
  seg = seg || 24;
  // the road is below: a tyre losing its air is squashed flat there by just as much as the server lets the hub drop
  const down = norm(sub([0, -1, 0], mul(axis, -axis[1])));
  const defl = t.gone ? 0 : (R - rim) * 0.7 * (1 - t.pressure);
  const rimCol = [...(b.rimColor || [0.72, 0.73, 0.75]), 1], rimDark = rimCol.map((c, i) => i < 3 ? c * 0.55 : 1);
  const bright = rimCol[0] + rimCol[1] + rimCol[2] > 1.5;
  const rimMt = racing || b.rimStyle === 'steel' ? MT.painted : bright ? MT.alloy : MT.gloss;
  const dir = a => add(mul(u, Math.cos(a)), mul(v, Math.sin(a)));
  // which way is out (away from the car): the wheel's face is on that side
  const outSide = cf && dot(sub(centre, lerp3(cf.pr, cf.pf, 0.5)), axis) < 0 ? -1 : 1, ax = mul(axis, outSide);
  if (!t.gone) {
    const prof = racing ? PROFILE_SLICK : PROFILE_ROAD;
    const tread = [0.055, 0.055, 0.058, 1], groove = [0.03, 0.03, 0.032, 1], wall = [0.075, 0.075, 0.08, 1], cords = [0.36, 0.33, 0.3, 1];
    const ring = [];
    for (let i = 0; i <= seg; i++) {
      const d = dir(i / seg * Math.PI * 2), pts = [];
      for (const [fr0, fa, kind] of prof) {
        // shoulder blocks: every other step around the wheel is cut a little lower, so the blocks stand out
        const fr = kind === 3 && (i & 1) ? fr0 - 0.02 : fr0;
        const r = rim + (R - rim) * fr;
        let p = add(centre, add(mul(d, r), mul(axis, fa * hw)));
        // flattened where it meets the road, and the sidewall bulges out there
        const h = dot(sub(p, centre), down), lim = R - defl;
        if (defl > 0.002 && h > lim) {
          const ex = h - lim;
          p = add(sub(p, mul(down, ex)), mul(axis, fa * Math.min(0.5, ex / Math.max(0.01, defl)) * 0.35 * hw));
        }
        pts.push(p);
      }
      ring.push(pts);
    }
    // a tyre that is coming apart: chunks of tread gone down to the cords, more of them the worse it is
    const torn = Math.max(0, 0.5 - t.health) * 2;
    B.solid.mt = MT.rubber;
    gridSmooth(B.solid, ring, (i, j) => {
      const k0 = prof[j][2], k1 = prof[j + 1][2];
      if (k0 === 0 && k1 === 0) return wall;
      if (torn > 0 && hash((i % seg) * 7 + index * 31 + 3) < torn) return cords;
      return k0 === 2 && k1 === 2 ? groove : tread;
    }, (i, j) => prof[j][2] !== 0 || prof[j + 1][2] !== 0);
  }
  // the rim: bent out of round once collapsed
  const crushed = a => t.broken ? 0.55 + 0.45 * Math.min(1, Math.abs(Math.sin(a * 2.5 + index)) + 0.25) : 1;
  const rimRing = (r, z) => { const out = []; for (let i = 0; i <= seg; i++) { const a = i / seg * Math.PI * 2; let p = add(centre, add(mul(dir(a), r * crushed(a)), mul(ax, z))); if (t.broken) { const h = dot(sub(p, centre), down), lim = rim * 0.55; if (h > lim) p = sub(p, mul(down, h - lim)); } out.push(p); } return out; };
  // barrel (dark inside), the flange lip round the outside, then the face
  const lipIn = rimRing(rim + 0.016, -hw * 0.96), barrelIn = rimRing(rim, -hw * 0.9), barrelOut = rimRing(rim, hw * 0.9), lip0 = rimRing(rim + 0.018, hw * 0.94), lip1 = rimRing(rim + 0.008, hw * 1.0), lip2 = rimRing(rim * 0.94, hw * 0.96);
  const open = !racing && b.rimStyle !== 'steel';
  B.solid.mt = MT.satin;
  for (let i = 0; i < seg; i++) {
    B.solid.quad(barrelIn[i], barrelIn[i + 1], barrelOut[i + 1], barrelOut[i], t.gone ? rimCol : rimDark);
    B.solid.quad(lipIn[i], lipIn[i + 1], barrelIn[i + 1], barrelIn[i], t.gone ? rimCol : rimDark);
  }
  B.solid.mt = rimMt;
  gridSmooth(B.solid, barrelOut.map((p, i) => [p, lip0[i], lip1[i], lip2[i]]), () => rimCol);
  const hubZ = hw * (open ? 0.42 : 0.58), faceR = rim * 0.94;
  if (!open) {
    // a pressed steel wheel: a dished face, vent holes round it, a hub and the nuts
    const dish0 = rimRing(faceR, hw * 0.9), dish1 = rimRing(rim * 0.72, hw * 0.62), dish2 = rimRing(rim * 0.42, hw * 0.66), hubR = rimRing(rim * 0.26, hw * 0.72);
    gridSmooth(B.solid, dish0.map((p, i) => [lip2[i], p, dish1[i], dish2[i], hubR[i]]), () => rimCol);
    B.solid.mt = MT.cavity;
    const holes = racing ? 0 : 6;
    for (let n = 0; n < holes; n++) {
      const a = (n + 0.5) / holes * Math.PI * 2;
      wheelBlock(B.solid, centre, ax, dir, a - 0.22, a + 0.22, rim * 0.6, rim * 0.8, hw * 0.6, hw * 0.665, hw * 0.6, hw * 0.665, [0.02, 0.02, 0.022, 1]);
    }
    B.solid.mt = rimMt;
    for (let i = 0; i < seg; i++) B.solid.tri(add(centre, mul(ax, hw * 0.74)), hubR[i + 1], hubR[i], rimDark);
  } else {
    // brake disc behind the spokes (turns with the wheel), its hat, and the caliper that stays put
    const dz = -hw * 0.25, dIn = rim * 0.42, dOut = rim * 0.8, th = 0.014;
    const discA = rimRing(dIn, dz + th), discB = rimRing(dOut, dz + th), discC = rimRing(dOut, dz - th), hat = rimRing(dIn * 0.95, hubZ - 0.01);
    B.solid.mt = MT.iron;
    const drilled = b.car === 'coupe' || b.car === 'boomer';
    for (let i = 0; i < seg; i++) {
      B.solid.quad(discA[i], discA[i + 1], discB[i + 1], discB[i], [0.5, 0.5, 0.51, 1]);
      B.solid.quad(discB[i], discB[i + 1], discC[i + 1], discC[i], [0.32, 0.32, 0.33, 1]);
    }
    if (drilled) for (let n = 0; n < 18; n++) {
      const a = n / 18 * Math.PI * 2, r = dIn + (dOut - dIn) * (0.35 + 0.3 * (n % 3) / 2);
      const p = add(add(centre, mul(dir(a), r)), mul(ax, dz + th + 0.0008)), s = 0.0045, e1 = mul(dir(a), s), e2 = mul(dir(a + Math.PI / 2), s);
      B.solid.quad(add(p, add(e1, e2)), add(p, sub(e2, e1)), sub(p, add(e1, e2)), add(p, sub(e1, e2)), [0.04, 0.04, 0.045, 1]);
    }
    B.solid.mt = MT.steel;
    for (let i = 0; i < seg; i++) B.solid.quad(discA[i], discA[i + 1], hat[i + 1], hat[i], [0.22, 0.22, 0.23, 1]);
    if (cf && uFixed) drawCaliper(b, w, centre, axis, uFixed, cf);
    // the spokes: real bars from the hub to the rim, dished towards the outside
    B.solid.mt = rimMt;
    const style = b.rimStyle, spokes = style === 'five' ? 5 : style === 'mesh' ? 15 : 6;
    const half = style === 'five' ? 0.2 : style === 'mesh' ? 0.045 : 0.09;
    const spoke = (a, w0, w1, z0, z1) => wheelBlock(B.solid, centre, ax, dir, a - w0, a + w0, rim * 0.27, faceR, hubZ - 0.02, hubZ + 0.012, hw * 0.78 - 0.02, hw * 0.9, rimCol);
    for (let n = 0; n < spokes; n++) {
      const a = n / spokes * Math.PI * 2;
      if (style === 'mesh') {
        // cross-laced: each position has two thin spokes leaning opposite ways, and a ring of rivets at the lip
        for (const lean of [-0.12, 0.12]) {
          const P0 = add(add(centre, mul(dir(a - lean), rim * 0.3)), mul(ax, hubZ + 0.01)), P1 = add(add(centre, mul(dir(a + lean), faceR)), mul(ax, hw * 0.88));
          const side = mul(norm(cross(ax, sub(P1, P0))), 0.006), up = mul(ax, 0.008);
          B.solid.quad(add(P0, add(side, up)), add(P1, add(side, up)), add(P1, sub(up, side)), add(P0, sub(up, side)), rimCol);
          B.solid.quad(add(P0, side), add(P1, side), add(P1, add(side, up)), add(P0, add(side, up)), rimDark);
          B.solid.quad(sub(P0, side), sub(P1, side), add(P1, sub(up, side)), add(P0, sub(up, side)), rimDark);
        }
      } else if (style === 'five') spoke(a, half, half * 0.55);
      else { spoke(a - 0.1, half * 0.6, half * 0.5); spoke(a + 0.1, half * 0.6, half * 0.5); }
    }
    // the hub: a raised boss and its centre cap
    const boss = rimRing(rim * 0.3, hubZ + 0.012), capR = rimRing(rim * 0.16, hubZ + 0.022);
    for (let i = 0; i < seg; i++) {
      B.solid.quad(boss[i], boss[i + 1], capR[i + 1], capR[i], rimCol);
      B.solid.tri(add(centre, mul(ax, hubZ + 0.026)), capR[i + 1], capR[i], style === 'mesh' ? [0.75, 0.76, 0.78, 1] : rimDark);
    }
  }
  // lug nuts round the hub
  B.solid.mt = MT.chrome;
  const nutZ = open ? hubZ + 0.012 : hw * 0.72, nutCol = racing ? [0.85, 0.8, 0.45, 1] : [0.8, 0.8, 0.82, 1];
  for (let n = 0; n < 5; n++) {
    const a = n / 5 * Math.PI * 2 + 0.3, p = add(add(centre, mul(ax, nutZ)), mul(dir(a), rim * (open ? 0.22 : 0.34)));
    cylinder(B.solid, add(p, mul(ax, 0.008)), ax, u, racing ? 0.016 : 0.011, 0.009, 6, nutCol, nutCol, nutCol);
  }
  B.solid.mt = MT.plastic;
}
// what hangs under the floor, drawn from its own nodes (it bends, breaks and falls off with them), and the suspension arms
const UNDER_COL = { gearbox: [0.55, 0.56, 0.58, 1], differential: [0.2, 0.2, 0.21, 1], driveshaft: [0.25, 0.25, 0.27, 1], exhaust: [0.5, 0.42, 0.36, 1],
  fuel_tank: [0.12, 0.12, 0.13, 1], skid_plate: [0.62, 0.63, 0.66, 1], crossmember_f: [0.1, 0.1, 0.11, 1], crossmember_r: [0.1, 0.1, 0.11, 1] };
function drawUnderbody(b) {
  if (!b.under) return;
  for (const u of b.under) {
    const p = u.n.map(i => P(b, i)), col = UNDER_COL[u.name] || [0.3, 0.3, 0.3, 1];
    if (u.kind === 'box') {
      [[0, 1, 3, 2], [4, 6, 7, 5], [0, 2, 6, 4], [1, 5, 7, 3], [2, 3, 7, 6], [0, 4, 5, 1]].forEach(q => { B.solid.quad(p[q[0]], p[q[1]], p[q[2]], p[q[3]], col); B.solid.quad(p[q[3]], p[q[2]], p[q[1]], p[q[0]], col); });
    } else if (u.kind === 'plate') {
      B.solid.quad(p[0], p[1], p[3], p[2], col); B.solid.quad(p[2], p[3], p[1], p[0], col);
    } else {
      for (let k = 0; k + 1 < p.length; k++) {
        const d = sub(p[k + 1], p[k]), l = len(d);
        if (l < 1e-3 || l > 4) continue;                            // a pipe pulled apart is not drawn as one
        const axis = mul(d, 1 / l);
        let uu = cross(axis, [0, 1, 0]); uu = len(uu) < 0.05 ? [1, 0, 0] : norm(uu);
        cylinder(B.solid, lerp3(p[k], p[k + 1], 0.5), axis, uu, u.r || 0.04, l * 0.5, 8, col, col, col);
      }
    }
  }
  // the swing arms: from each hub node to its subframe pivots
  if (b.pivots) for (let k = 0; k < 4; k++) {
    const w = b.wheels[k], pv = k < 2 ? [b.pivots[0], b.pivots[1]] : [b.pivots[2], b.pivots[3]];
    for (const hub of [w.i]) for (const q of pv) {
      const a = P(b, hub), c = P(b, q), d = sub(c, a), l = len(d);
      if (l < 1e-3 || l > 2.5) continue;
      const axis = mul(d, 1 / l); let uu = cross(axis, [0, 1, 0]); uu = len(uu) < 0.05 ? [1, 0, 0] : norm(uu);
      cylinder(B.solid, lerp3(a, c, 0.5), axis, uu, 0.018, l * 0.5, 6, [0.16, 0.16, 0.17, 1], [0.16, 0.16, 0.17, 1], [0.16, 0.16, 0.17, 1]);
    }
  }
}
// a tyre that has come off: drawn from its own soft-body nodes (two tread rings, two bead rings)
function drawLooseTyre(b, wantShadow, shadowCol, drop) {
  const n = b.segments || 12, p = i => P(b, i);
  if (p(0)[1] < -100) return;                   // still waiting in the pool
  const tread = [0.07, 0.07, 0.075, 1], wall = [0.09, 0.09, 0.1, 1];
  for (let k = 0; k < n; k++) {
    const k1 = (k + 1) % n;
    const a0 = p(k), a1 = p(k1), b0 = p(n + k), b1 = p(n + k1), c0 = p(2 * n + k), c1 = p(2 * n + k1), d0 = p(3 * n + k), d1 = p(3 * n + k1);
    B.solid.quad(a0, a1, b1, b0, tread); B.solid.quad(b0, b1, a1, a0, tread);
    B.solid.quad(a0, c0, c1, a1, wall); B.solid.quad(a1, c1, c0, a0, wall);
    B.solid.quad(b0, b1, d1, d0, wall); B.solid.quad(d0, d1, b1, b0, wall);
    if (wantShadow) B.shadow.quad(drop(a0), drop(a1), drop(b1), drop(b0), shadowCol);
  }
}

// ---------------------------------------------------------------- tyre smoke, sparks, rubber marks
// One shared pool of particles for every car: smoke from hot sliding tyres, sparks from bare rims. The server says how
// much each wheel smokes or sparks (from its real slip, load and temperature); here it only becomes something to see.
const FX = { n: 0, max: 1400, p: new Float32Array(1400 * 9), last: 0 };   // x y z vx vy vz age life kind(0 smoke, 1 spark, 2 burst)
function fxEmit(x, y, z, vx, vy, vz, life, kind) {
  let i = FX.n < FX.max ? FX.n++ : (Math.random() * FX.max) | 0;
  const o = i * 9; FX.p[o] = x; FX.p[o + 1] = y; FX.p[o + 2] = z; FX.p[o + 3] = vx; FX.p[o + 4] = vy; FX.p[o + 5] = vz; FX.p[o + 6] = 0; FX.p[o + 7] = life; FX.p[o + 8] = kind;
}
const blownSeen = new Map();
function emitWheelEffects(b, wi) {
  if (!frame || !b.wheels) return;
  const now = performance.now(), dt = Math.min(0.05, (now - (b.fxT || now)) / 1000); b.fxT = now;
  const c = P(b, b.ref[0]);
  if (len(sub(c, camPos)) > 140) return;                  // too far away to see
  for (let k = 0; k < 4; k++) {
    const o = wi + k * 6, flags = frame[o + 2] | 0, smoke = frame[o + 4] || 0, sparks = frame[o + 5] || 0, w = b.wheels[k];
    if (flags & 2) continue;
    const hub = lerp3(P(b, w.i), P(b, w.o), 0.5), ground = [hub[0], hub[1] - (flags & 4 ? (w.rim || 0.2) : w.r), hub[2]];
    const vel = b.prevHub && b.prevHub[k] && dt > 0 ? mul(sub(hub, b.prevHub[k]), 1 / dt) : [0, 0, 0];
    (b.prevHub || (b.prevHub = []))[k] = hub;
    if (smoke > 0.02) {
      const nEmit = smoke * 70 * dt * (S.quality > 0 ? 1 : 0.5);
      for (let e = 0; e < nEmit || Math.random() < nEmit - e; e++) {
        fxEmit(ground[0] + (Math.random() - 0.5) * 0.3, ground[1] + 0.12, ground[2] + (Math.random() - 0.5) * 0.3,
          vel[0] * 0.35 + (Math.random() - 0.5) * 1.2, 0.6 + Math.random() * 0.8, vel[2] * 0.35 + (Math.random() - 0.5) * 1.2, 1.8 + smoke * 2.2, 0);
        if (e > 8) break;
      }
    }
    if (sparks > 0.05) {
      const nEmit = sparks * 120 * dt;
      for (let e = 0; e < nEmit; e++) fxEmit(ground[0], ground[1] + 0.03, ground[2], -vel[0] * 0.3 + (Math.random() - 0.5) * 5, 1 + Math.random() * 3, -vel[2] * 0.3 + (Math.random() - 0.5) * 5, 0.25 + Math.random() * 0.3, 1);
    }
    // a blowout: a bang and a puff of rubber dust
    const key = b.off * 4 + k, was = blownSeen.get(key) || 0, blown = flags & 16;
    if (blown && !was) {
      for (let e = 0; e < 26; e++) fxEmit(ground[0], ground[1] + 0.2, ground[2], (Math.random() - 0.5) * 6 + vel[0] * 0.5, Math.random() * 4, (Math.random() - 0.5) * 6 + vel[2] * 0.5, 1.2, 2);
      if (len(sub(c, camPos)) < 60) sound.bang();
    }
    blownSeen.set(key, blown);
  }
}
function drawEffects() {
  const now = performance.now(), dt = Math.min(0.05, (now - (FX.last || now)) / 1000); FX.last = now;
  const camF = norm(sub(camTarget, camPos)), right = norm(cross(camF, [0, 1, 0])), up = cross(right, camF);
  for (let i = 0; i < FX.n; i++) {
    const o = i * 9;
    FX.p[o + 6] += dt;
    if (FX.p[o + 6] > FX.p[o + 7]) { // dead: the last one takes its place
      FX.n--; for (let q = 0; q < 9; q++) FX.p[o + q] = FX.p[FX.n * 9 + q]; i--; continue;
    }
    const kind = FX.p[o + 8], age = FX.p[o + 6] / FX.p[o + 7];
    if (kind === 1) FX.p[o + 4] -= 9.8 * dt;                                          // sparks fall
    else { FX.p[o + 3] *= 1 - 1.2 * dt; FX.p[o + 4] = FX.p[o + 4] * (1 - 0.8 * dt) + 0.25 * dt; FX.p[o + 5] *= 1 - 1.2 * dt; }  // smoke drifts up and slows
    FX.p[o] += FX.p[o + 3] * dt; FX.p[o + 1] += FX.p[o + 4] * dt; FX.p[o + 2] += FX.p[o + 5] * dt;
    if (kind !== 1 && FX.p[o + 1] < 0.05) FX.p[o + 1] = 0.05;
    const p = [FX.p[o], FX.p[o + 1], FX.p[o + 2]];
    if (kind === 1) {
      const sz = 0.03, a = add(p, add(mul(right, -sz), mul(up, -sz))), b2 = add(p, add(mul(right, sz), mul(up, -sz))), c2 = add(p, add(mul(right, sz), mul(up, sz))), d = add(p, add(mul(right, -sz), mul(up, sz)));
      B.unlit.quad(a, b2, c2, d, [1, 0.75 - 0.4 * age, 0.25, 1]);
    } else {
      // a soft round puff: dense in the middle, fading out to nothing at its edge
      const sz = (kind === 2 ? 0.25 : 0.35) + age * (kind === 2 ? 1.2 : 2.2), alpha = (kind === 2 ? 0.55 : 0.38) * (1 - age) * Math.min(1, age * 8);
      const g = kind === 2 ? 0.22 : 0.86, mid = [g, g, g * 1.02, alpha], rim = [g, g, g * 1.02, 0];
      let prev = add(p, mul(right, sz));
      for (let k = 1; k <= 8; k++) {
        const a = k / 8 * Math.PI * 2, q = add(p, add(mul(right, Math.cos(a) * sz), mul(up, Math.sin(a) * sz)));
        B.glass.v3(p[0], p[1], p[2], 0, 1, 0, mid); B.glass.v3(prev[0], prev[1], prev[2], 0, 1, 0, rim); B.glass.v3(q[0], q[1], q[2], 0, 1, 0, rim);
        prev = q;
      }
    }
  }
}
// rubber marks: sent by the server as they are laid (they follow each wheel's real path), kept here for minutes
const MARKS = { a: new Float32Array(9000 * 9), n: 0, head: 0, max: 9000 };
function addMarks(m) {
  const t = performance.now() / 1000;
  for (let i = 0; i + 7 < m.length; i += 8) {
    const o = MARKS.head * 9;
    for (let q = 0; q < 8; q++) MARKS.a[o + q] = m[i + q];
    MARKS.a[o + 8] = t;
    MARKS.head = (MARKS.head + 1) % MARKS.max; MARKS.n = Math.min(MARKS.max, MARKS.n + 1);
  }
}
function drawMarks() {
  const t = performance.now() / 1000, life = 600;
  for (let i = 0; i < MARKS.n; i++) {
    const o = i * 9, age = t - MARKS.a[o + 8];
    if (age > life) continue;
    const ax = MARKS.a[o], ay = MARKS.a[o + 1], az = MARKS.a[o + 2], bx = MARKS.a[o + 3], by = MARKS.a[o + 4], bz = MARKS.a[o + 5];
    if (Math.abs(ax - camPos[0]) > 160 || Math.abs(az - camPos[2]) > 160) continue;
    let dx = bx - ax, dz = bz - az; const l = Math.hypot(dx, dz) || 1; dx /= l; dz /= l;
    const hw = MARKS.a[o + 6] * 0.5, px = -dz * hw, pz = dx * hw;
    const alpha = Math.min(0.85, 0.35 + MARKS.a[o + 7] * 0.6) * (1 - age / life);
    B.shadow.quad([ax + px, ay, az + pz], [bx + px, by, bz + pz], [bx - px, by, bz - pz], [ax - px, ay, az - pz], [0.02, 0.02, 0.02, alpha]);
  }
}
// ---------------------------------------------------------------- the driver's window net (stock cars)
// The glass triangles of the driver's side window, next to the seat. They are not drawn as glass; a net of woven
// webbing straps is laid across the same opening, bound to the same corners, so it bends with the body.
function netTriangles(vis, seat) {
  const has = new Uint8Array(vis.nt), list = [];
  for (let t = 0; t < vis.nt; t++) {
    if (vis.m[t] !== 1 || vis.t[t * 3] >= vis.interior) continue;
    const a = vis.t[t * 3] * 3, b = vis.t[t * 3 + 1] * 3, c = vis.t[t * 3 + 2] * 3, v = vis.v;
    const cx = (v[a] + v[b] + v[c]) / 3, cz = (v[a + 2] + v[b + 2] + v[c + 2]) / 3;
    const ux = v[b] - v[a], uy = v[b + 1] - v[a + 1], uz = v[b + 2] - v[a + 2], wx = v[c] - v[a], wy = v[c + 1] - v[a + 1], wz = v[c + 2] - v[a + 2];
    const nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx, nl = Math.hypot(nx, ny, nz) || 1;
    if (cx * seat[0] <= 0 || Math.abs(nx / nl) < 0.5 || cz < seat[1] - 0.5 || cz > seat[1] + 0.8) continue;
    has[t] = 1; list.push(t);
  }
  // the opening's outline: edges that belong to one net triangle only
  const edges = new Map();
  for (const t of list) for (let e = 0; e < 3; e++) {
    const i = vis.t[t * 3 + e], j = vis.t[t * 3 + (e + 1) % 3], key = Math.min(i, j) + ':' + Math.max(i, j);
    edges.set(key, (edges.get(key) || 0) + 1);
  }
  const outline = [];
  for (const [key, n] of edges) if (n === 1) outline.push(key.split(':').map(Number));
  return { has, list, outline };
}
function drawWindowNet(vis, sp) {
  const net = vis.net, V = vis.v, T = vis.t, strap = 0.011, pitch = 0.07, col = [0.035, 0.035, 0.04, 1], edge = [0.05, 0.05, 0.055, 1];
  const cur = i => [sp[i * 3], sp[i * 3 + 1], sp[i * 3 + 2]];
  const ribbon = (p, q, nrm, w, c) => {
    const d = sub(q, p), side = mul(norm(cross(nrm, d)), w * 0.5);
    const a = add(p, side), b = add(q, side), c2 = sub(q, side), e = sub(p, side);
    B.solid.quad(a, b, c2, e, c); B.solid.quad(e, c2, b, a, c);
  };
  for (const t of net.list) {
    const ia = T[t * 3], ib = T[t * 3 + 1], ic = T[t * 3 + 2];
    const r = [ia, ib, ic].map(i => [V[i * 3 + 2], V[i * 3 + 1]]);       // the opening in its own plane: along the car (z) and up (y)
    const p = [cur(ia), cur(ib), cur(ic)];
    const nrm = norm(cross(sub(p[1], p[0]), sub(p[2], p[0])));
    // set back a little from the skin, inside the opening, where a real net hangs from its mounts
    const inset = mul(nrm, -0.02 * Math.sign(dot(nrm, sub(p[0], lerp3(p[1], p[2], 0.5))) || 1));
    for (let axis = 0; axis < 2; axis++) {
      const lo = Math.min(r[0][axis], r[1][axis], r[2][axis]), hi = Math.max(r[0][axis], r[1][axis], r[2][axis]);
      for (let g = Math.ceil(lo / pitch) * pitch; g < hi; g += pitch) {
        // where the line (z or y = g) crosses the triangle's edges, as points on the bent panel
        const hits = [];
        for (let e = 0; e < 3; e++) {
          const a = r[e], b = r[(e + 1) % 3], da = a[axis] - g, db = b[axis] - g;
          if (da * db > 0 || da === db) continue;
          const s = da / (da - db);
          hits.push(add(lerp3(p[e], p[(e + 1) % 3], s), inset));
          if (hits.length === 2) break;
        }
        if (hits.length === 2) ribbon(hits[0], hits[1], nrm, strap, col);
      }
    }
  }
  // the border strap round the whole opening
  for (const [i, j] of net.outline) {
    ribbon(cur(i), cur(j), [1, 0, 0], 0.035, edge);
  }
}
function drawChunk(b) {
  const p = i => P(b, i);
  if (p(0)[1] < -100) return;
  const col = [0.06, 0.06, 0.065, 1];
  for (let t = 0; t < b.tris.length; t += 3) { const a = p(b.tris[t]), c = p(b.tris[t + 1]), d = p(b.tris[t + 2]); B.solid.tri(a, c, d, col); B.solid.tri(a, d, c, col); }
}

// ---------------------------------------------------------------- game state
let meta = { cars: [], scenarios: [] }, scene = null, frame = null, header = null, ws = null;
let screen = 'menu', prevScreen = 'menu', hudVisible = true, showBeams = false, garageView = 'body';
let camMode = 0, camPos = [6, 3, -8], camTarget = [0, 1, 0], camUp = [0, 1, 0], camBlend = 1, camFrom = null;
let orbit = { yaw: 0.7, pitch: 0.28, dist: 8 }, chaseDir = [0, 0, 1];
// the presentation camera eases towards a goal: drags, zooms, screen changes and car changes all only move the goal
let orbitGoal = { ...orbit }, orbitSeen = orbit, orbitVel = 0, focus = null, camBlendDur = 0.6, idleSpin = 0;
// set the goal (keeps what is not given); snap jumps straight there
function setOrbit(o, snap) { Object.assign(orbitGoal, o); if (snap) { orbit = { ...orbitGoal }; orbitSeen = orbit; focus = null; } }
// the workshop is the room round the showroom car
const indoor = () => !!(scene && scene.scenario === 'showroom');
let indicator = 0, blinkOn = false, lastBlink = false;
const keys = {};
let lastInput = '', lastPlastic = 0, wasRunning = true;
// on foot: the server sends where the driver stands; heading and looking up/down are the player's own (mouse, A/D)
let passenger = false, rideRight = false, camBeforeRide = -1;
let onFoot = false, walkInit = false, walkYaw = 0, walkPitch = 0.15, walkPhase = 0, footCam = 0;

const SEATS = { brick: [0.36, 0.3, 0.24], jdm_sedan: [0.2, 0.2, 0.22], jdm_coupe: [0.12, 0.12, 0.13], jdm_wagon: [0.18, 0.2, 0.26], boomer: [0.2, 0.17, 0.14], pickup: [0.4, 0.26, 0.15], sedan: [0.62, 0.56, 0.46], hatchback: [0.27, 0.29, 0.33], wagon: [0.5, 0.39, 0.28], coupe: [0.42, 0.07, 0.07] };
const PART_COLOURS = { bumper_front: [0.2, 0.21, 0.23], bumper_rear: [0.2, 0.21, 0.23], engine: [0.3, 0.31, 0.33], radiator: [0.12, 0.13, 0.14] };
const hash = i => { const x = Math.sin(i * 127.1 + 11.7) * 43758.5453; return x - Math.floor(x); };

function setScene(s) {
  if (scene) panesRelease(scene.bodies);
  CHIPS.p.length = 0;
  scene = s; frame = null; lastPlastic = 0; MARKS.n = 0; MARKS.head = 0; FX.n = 0;
  MapView.load(s.map || null);
  let off = s.header || 42;   // after the header (Session.HeaderFloats)
  for (const b of s.bodies) {
    b.off = off; off += b.nodes * 3; b.glassState = new Uint8Array(b.tris.length / 3); b.rest = null;
    s.posEnd = off;
    b.cols = [];
    for (let t = 0; t < b.tris.length / 3; t++) {
      const part = b.parts[b.triPart[t]] || '';
      let c = b.color ? b.color.slice() : [0.62, 0.3, 0.22];
      if (PART_COLOURS[part]) c = PART_COLOURS[part].slice();
      else if (b.car === 'pickup') {            // worn paint: faded panels and rust patches
        const h = hash(t);
        if (part.startsWith('bumper')) c = [0.62, 0.63, 0.64];
        else if (h < 0.16) c = [0.42, 0.25, 0.16];
        else c = c.map(x => x * (0.8 + 0.3 * hash(t + 50)));
      } else if (part === 'hood' || part === 'trunk') c = c.map(x => x * 0.94);
      if (!b.color) c = c.map(x => x * (0.85 + 0.25 * hash(t)));
      b.cols.push(c);
    }
  }
  // cars with the same body share one mesh: the server sends it once
  for (const b of s.bodies) if (b.visualRef !== undefined) b.visual = s.bodies[b.visualRef].visual;
  for (const b of s.bodies) {
    if (!b.visual) continue;
    const q = b.visual, nv = q.v.length / 3, nt = q.t.length / 3;
    const vis = b.vis = { nv, nt, v: Float32Array.from(q.v), t: Int32Array.from(q.t), m: Uint8Array.from(q.m), bt: Int32Array.from(q.bt), bd: Float32Array.from(q.bd),
      seams: q.seams, anchors: q.anchors, interior: q.interior, rg: q.rg ? Int8Array.from(q.rg) : null, ready: false,
      lodc: q.lod ? Uint8Array.from(q.lod) : null, extra: q.extra || q.interior, detail: q.detail || q.interior, sp: new Float32Array(nv * 3), sn: new Float32Array(nv * 3), rest: new Float32Array(nt * 3), glass: new Uint8Array(nt), tc: new Float32Array(b.tris.length * 4) };
    for (let t = 0; t < nt; t++) for (let e = 0; e < 3; e++) {
      const i = vis.t[t * 3 + e] * 3, j = vis.t[t * 3 + (e + 1) % 3] * 3;
      vis.rest[t * 3 + e] = Math.hypot(vis.v[i] - vis.v[j], vis.v[i + 1] - vis.v[j + 1], vis.v[i + 2] - vis.v[j + 2]);
    }
    // neighbours of every outer skin vertex (for smoothing the displacement field) and the car's rest frame
    {
      const nOut = q.interior, sets = Array.from({ length: nOut }, () => new Set());
      for (let t = 0; t < nt; t++) {
        const a = vis.t[t * 3], c = vis.t[t * 3 + 1], d = vis.t[t * 3 + 2];
        if (a >= nOut || c >= nOut || d >= nOut) continue;
        // only within one panel: the body around an open door must not be dragged along with it
        if (vis.rg && (vis.rg[a] !== vis.rg[c] || vis.rg[c] !== vis.rg[d])) continue;
        sets[a].add(c); sets[a].add(d); sets[c].add(a); sets[c].add(d); sets[d].add(a); sets[d].add(c);
      }
      vis.adjStart = new Int32Array(nOut + 1);
      for (let i = 0; i < nOut; i++) vis.adjStart[i + 1] = vis.adjStart[i] + sets[i].size;
      vis.adj = new Int32Array(vis.adjStart[nOut]);
      for (let i = 0; i < nOut; i++) { let k = vis.adjStart[i]; for (const j of sets[i]) vis.adj[k++] = j; }
      vis.disp = new Float32Array(nOut * 3); vis.disp2 = new Float32Array(nOut * 3); vis.raw = new Float32Array(nOut);
      if (b.refRest) {
        const R = b.refRest[0], F = b.refRest[1], Lf = b.refRest[2];
        const f0 = norm(sub(F, R)), up0 = norm(cross(sub(Lf, R), f0)), r0 = norm(cross(up0, f0));
        vis.local = new Float32Array(nOut * 3);
        for (let i = 0; i < nOut; i++) {
          const rel = [vis.v[i * 3] - R[0], vis.v[i * 3 + 1] - R[1], vis.v[i * 3 + 2] - R[2]];
          vis.local[i * 3] = dot(rel, r0); vis.local[i * 3 + 1] = dot(rel, up0); vis.local[i * 3 + 2] = dot(rel, f0);
        }
      }
    }
    vis.zLo = 1e9; vis.zHi = -1e9;
    for (let i = 0; i < q.interior; i++) { vis.zLo = Math.min(vis.zLo, vis.v[i * 3 + 2]); vis.zHi = Math.max(vis.zHi, vis.v[i * 3 + 2]); }
    vis.zLen = vis.zHi - vis.zLo;
    // a patrol car carries the force's paint and lettering, printed like a racing livery
    if (b.police && !b.livery) b.livery = { police: b.police };
    if (b.livery) { if (!q.livGeo) q.livGeo = Livery.layout(vis, b.axles); vis.liv = q.livGeo; }
    if (b.seat) vis.net = netTriangles(vis, b.seat);
    bodyColours(b);
  }
  // one livery layer per racing car
  let layers = 0;
  for (const b of s.bodies) b.livLayer = b.vis && b.livery ? layers++ : -1;
  liveryTexture(layers);
  for (const b of s.bodies) paintLivery(b);
  if (layers) { gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D_ARRAY, LIV.tex); gl.generateMipmap(gl.TEXTURE_2D_ARRAY); }
  s.wheelOff = off;
  s.cars = s.bodies.filter(b => b.car);
  s.player = s.bodies.find(b => b.player) || s.bodies[0];
  s.colOff = off + s.cars.length * 24;
  let dmg = s.colOff + s.colliders.length;
  for (const b of s.cars) { b.dmgOff = dmg; dmg += b.nodes; }
  s.cars.forEach((b, i) => { b.flapOff = dmg + i; b.lightOff = dmg + s.cars.length + i; b.blinkPhase = hash(i * 7 + 3) * 667; });
  s.frameLen = dmg + s.cars.length * 2;
  SNAP.reset();
  if (screen === 'hud') camBlend = 1;
  $('test').innerHTML = '<b>' + s.title + '</b>';
  onFoot = false; walkInit = false;
  if (screen === 'livery') previewLivery();
  if (veil.waiting) veil.arrived = performance.now();
}

// Paint finish per car: [roughness, metallic flake, clear coat, occlusion]. Old work trucks have tired single-stage paint,
// the road cars a metallic base under clear coat, racing cars a solid colour under a thick clear (the livery is printed in it).
const PAINT = { pickup: [0.58, 0, 0.18, 1], tow_truck: [0.42, 0, 0.55, 1], sedan: [0.34, 0.55, 1, 1], hatchback: [0.32, 0.6, 1, 1], wagon: [0.34, 0.55, 1, 1],
  coupe: [0.3, 0.05, 1, 1], boomer: [0.3, 0.5, 1, 1],
  // silver is a real metallic: fine aluminium flake under the clear coat; the coupe a solid white; the estate a deep pearl blue
  jdm_sedan: [0.27, 0.85, 1, 1], jdm_coupe: [0.3, 0.02, 1, 1], jdm_wagon: [0.3, 0.6, 1, 1], brick: [0.5, 0.35, 1, 1] };
// what each body material is drawn as: batch (0 lit, 1 glass, 2 glowing), surface material, colour
const BODY_MT = { 2: MT.plastic, 12: MT.cavity, 13: [0.7, 0, 0.1, 1], 14: MT.fabric, 15: MT.cabin, 16: [0.98, 0, 0, 0.45], 17: [0.95, 0, 0, 0.7], 18: [0.75, 0, 0, 0.55],
  20: MT.chrome, 22: [0.05, 1, 0, 1], 23: MT.housing, 24: MT.rubber, 25: MT.cavity, 26: MT.gloss, 27: MT.mirror, 29: MT.core, 31: MT.satin, 33: [0.2, 0, 0.6, 0.8] };
// the colour of every panel of a car's detailed body (paint, trim, interior)
function bodyColours(b) {
  const vis = b.vis, nt = vis.nt;
  {
    const paint = b.color, worn = b.car === 'pickup';
    const paintMt = PAINT[b.car] || (b.livery ? [0.3, 0.05, 1, 1] : [0.36, 0.4, 1, 1]);
    vis.col = []; vis.mt = []; vis.kind = new Uint8Array(nt);
    for (let t = 0; t < nt; t++) {
      const m = vis.m[t], h = hash(t >> 1);
      let c, mt = BODY_MT[m] || MT.plastic, kind = 0;
      if (m === 0 || m === 10 || m === 11) { c = worn ? (h < 0.025 ? [0.42, 0.27, 0.17] : paint.map(x => x * (0.93 + 0.1 * hash((t >> 1) + 50)))) : paint.map(x => x * (m === 0 ? 1 : 0.985)); mt = worn && h < 0.025 ? MT.card : paintMt; }
      else if (m === 1) { c = [0.2, 0.26, 0.3, 0.3]; mt = MT.glass; kind = 1; }
      else if (m === 2) c = [0.035, 0.035, 0.04];
      // the corners of the nose and tail: painted bumper covers (the old pickup has chrome, the wrecker bare black steel)
      else if (m === 3) { c = worn ? [0.68, 0.69, 0.71] : b.car === 'tow_truck' ? [0.07, 0.07, 0.075] : paint.slice(); mt = worn ? MT.chrome : b.car === 'tow_truck' ? MT.painted : paintMt; }
      // a stock car's lamps are printed decals on the bodywork: they do not light up
      else if (m >= 4 && m <= 9 && b.racing) { c = m === 4 ? [0.78, 0.78, 0.75] : m === 5 ? [0.5, 0.05, 0.05] : [0.85, 0.5, 0.08]; mt = [0.3, 0.05, 1, 1]; }
      else if (m >= 4 && m <= 9) kind = 2;
      else if (m === 12) c = worn ? [0.5, 0.51, 0.53] : [0.03, 0.03, 0.035];
      else if (m === 13) c = paint.map(x => x * 0.55);
      else if (m === 14 || m === 18) { c = (SEATS[b.car] || [0.3, 0.3, 0.32]).map(x => x * (m === 18 ? 0.78 : 1) * (worn ? 0.85 + 0.3 * hash(t >> 1) : 1)); }
      else if (m === 15) c = worn ? [0.2, 0.16, 0.12] : [0.07, 0.07, 0.075];
      else if (m === 16) c = worn ? [0.17, 0.14, 0.11] : [0.1, 0.1, 0.11];
      else if (m === 17) c = worn ? [0.55, 0.5, 0.42] : [0.66, 0.64, 0.6];
      else if (m === 19) { c = [0.9, 0.9, 0.84]; kind = 2; }
      else if (m === 20) c = [0.9, 0.9, 0.92];
      else if (m === 21) { c = [0.85, 0.88, 0.9, 0.06]; mt = MT.glass; kind = 1; }
      else if (m === 22) c = [0.95, 0.95, 0.96];
      else if (m === 23) c = [0.05, 0.052, 0.056];
      else if (m === 24) c = [0.022, 0.022, 0.024];
      else if (m === 25) c = [0.012, 0.012, 0.013];
      else if (m === 26) c = [0.018, 0.018, 0.02];
      else if (m === 27) c = [0.75, 0.77, 0.8];
      else if (m === 28) kind = 2;
      else if (m === 29) c = [0.13, 0.13, 0.14];
      else if (m === 30) { c = [0.62, 0.03, 0.03, 0.5]; mt = MT.glass; kind = 1; }
      else if (m === 31) c = [0.55, 0.56, 0.58];
      else if (m === 32) { c = [0.03, 0.06, 0.09]; kind = 2; }
      else if (m === 33) c = [0.88, 0.88, 0.86];
      else if (m === 34 || m === 35) kind = 2;                 // the police light bar's red and blue halves
      else c = [1, 1, 1];
      vis.col.push(c || [1, 1, 1]); vis.mt.push(mt); vis.kind[t] = kind;
    }
  }
}
// headlights and running lights fade up when a car is presented in the garage (1 = on)
let lampLevel = 1;

const P = (b, i) => { const o = b.off + i * 3; return [frame[o], frame[o + 1], frame[o + 2]]; };

function carFrame(b) {
  const pf = P(b, b.ref[0]), pr = P(b, b.ref[1]), pl = P(b, b.ref[2]);
  const f = norm(sub(pf, pr)), l = sub(pl, pr), up = norm(cross(l, f));
  return { pf, pr, f, l, up, right: norm(cross(up, f)), L: len(sub(pf, pr)) };
}

// roof flaps of the stock cars: two panels at the back of the roof, hinged at their front edge. Flat they show
// as thin outlines; when the car slides or starts to lift off they stand up into the airflow.
const RACING_CARS = new Set(['stock_classic', 'stock_fastback', 'stock_1998', 'stock_2008', 'stock_modern']);
function drawRoofFlaps(b, open) {
  const cf = carFrame(b), roof = P(b, b.ref[3]);
  const ang = open * 1.13;                                   // up to 65 degrees
  const back = add(mul(cf.f, -Math.cos(ang)), mul(cf.up, Math.sin(ang)));
  const len0 = 0.42, half = 0.27;
  for (const side of [-1, 1]) {
    const c = add(add(roof, mul(cf.right, side * 0.31)), add(mul(cf.f, 0.66), mul(cf.up, 0.012)));
    const h0 = add(c, mul(cf.right, -half)), h1 = add(c, mul(cf.right, half));
    const t0 = add(h0, mul(back, len0)), t1 = add(h1, mul(back, len0));
    if (open < 0.02) {
      // folded flat: a dark seam shows where they are
      B.lines.line(h0, h1, [0.08, 0.08, 0.09, 1]); B.lines.line(t0, t1, [0.08, 0.08, 0.09, 1]);
      B.lines.line(h0, t0, [0.08, 0.08, 0.09, 1]); B.lines.line(h1, t1, [0.08, 0.08, 0.09, 1]);
      continue;
    }
    B.solid.quad(h0, h1, t1, t0, [0.16, 0.16, 0.18, 1]);          // top face
    B.solid.quad(h0, t0, t1, h1, [0.9, 0.91, 0.93, 1]);           // bright bare metal underneath, seen when they stand up
    // the opening they leave in the roof, where they lay flat
    const flat = mul(cf.f, -len0), sink = mul(cf.up, 0.004);
    B.solid.quad(add(h0, sink), add(h1, sink), add(add(h1, flat), sink), add(add(h0, flat), sink), [0.03, 0.03, 0.035, 1]);
  }
}

// ---------------------------------------------------------------- drawing one frame
function build(now) {
  for (const k in B) B[k].reset();
  BEACONS.length = 0;
  const onMap = scene && scene.map;
  // in the workshop the floor is its own concrete slab (drawn with the room); outside, the test ground
  if (!onMap && !indoor()) B.ground.quad([-700, 0, -700], [700, 0, -700], [700, 0, 700], [-700, 0, 700], [1, 1, 1, 1]);
  if (!scene || !frame) return;
  timed('b.marks', () => { drawMarks(); drawEffects(); drawChips(frameDt); if (MapView.active && MapView.sky === 'winter') drawSnowfall(now); });
  let tCar = performance.now();
  const lap = name => { const t = performance.now(); PERF.mark(name, t - tCar); tCar = t; };
  if (MapView.active) {
    drawSignals(now);
    // the nearest light sources glow at night
    if (MapView.night) for (const l of MapView.lights()) {
      const dx = l.p[0] - camPos[0], dz = l.p[2] - camPos[2];
      if (dx * dx + dz * dz < 110 * 110) halo(l.p, l.c, 0.6 + l.r * 0.05);
    }
  }
  // indoors the soft contact shadow is computed on the floor itself (see contactShadow)
  const wantShadow = false, shadowCol = [0, 0, 0, 0.33];   // the sun's shadow map does the cars' shadows now (planar ones double them)
  const drop = p => shadowPoint(p[0], p[1], p[2]);

  // on a map the scenery is drawn by MapView; the obstacles are its walls, houses and trees
  if (!onMap) scene.colliders.forEach((c, i) => {
    if (c.kind === 'box') box(B.solid, c.center, c.half, c.axisZ, [0.78, 0.76, 0.7, 1]);
    else if (c.kind === 'cyl') cylinder(B.solid, add(c.base, [0, c.h / 2, 0]), [0, 1, 0], [1, 0, 0], c.r, c.h / 2, 14, [0.72, 0.7, 0.3, 1], [0.6, 0.6, 0.3, 1], [0.6, 0.6, 0.3, 1]);
    else if (c.kind === 'plane' && i > 0) { const y = -frame[scene.colOff + i]; box(B.solid, [0, y + 0.06, 0], [3.5, 0.06, 4], [0, 0, 1], [0.6, 0.61, 0.64, 1]); }
  });

  let wi = scene.wheelOff;
  // level of detail: full up close, outer body only further away, a rough shape far off, nothing behind the camera
  const camF = norm(sub(camTarget, camPos));
  lap('b.setup');
  for (const b of scene.bodies) {
    lap('b.other');
    if (b.debris) { drawLooseTyre(b, wantShadow, shadowCol, drop); continue; }
    if (b.chunk) { drawChunk(b); continue; }
    // near: within 12 m everything is live; up to 30 m the full body is kept as a cached skin moved with the car
    let lod = 0, near = true;
    if (b.car && !b.player) {
      const c = P(b, b.ref[0]), d = sub(c, camPos), dist = len(d);
      if (dist > 18 && dot(d, camF) < -0.3 * dist) { emitWheelEffects(b, wi); wi += 24; continue; }
      lod = dist > 150 ? 2 : dist > 30 ? 1 : 0;
      near = dist < 12;
    }
    const shadows = wantShadow && lod === 0;
    shadowPlaneFor(b);
    const hideSkin = screen === 'garage' && garageView === 'frame' && b.player;
    const hideHood = screen === 'garage' && garageView === 'hood' && b.player;
    if (b.vis && !hideSkin && lod < 2) {
      if (!near && !b.player) { drawVisualCached(b, hideHood, shadows, shadowCol, drop, lod); lap('b.skinFar'); }
      else { b.skinCache = null; drawVisual(b, hideHood, shadows, shadowCol, drop, lod); lap(b.player ? 'b.skinPlayer' : 'b.skinNear'); }
    }
    else if (lod === 2) {
      // far away: the physics shell itself, in the car's colour
      for (let t = 0, n = b.tris.length / 3; t < n; t++) B.solid.tri(P(b, b.tris[t * 3]), P(b, b.tris[t * 3 + 1]), P(b, b.tris[t * 3 + 2]), b.cols[t]);
    }
    else {
    const n = b.tris.length / 3;
      if (!b.rest) { b.rest = new Float32Array(n * 3); for (let t = 0; t < n; t++) for (let e = 0; e < 3; e++) b.rest[t * 3 + e] = len(sub(P(b, b.tris[t * 3 + e]), P(b, b.tris[t * 3 + (e + 1) % 3]))); }
      for (let t = 0; t < n; t++) {
        const p0 = P(b, b.tris[t * 3]), p1 = P(b, b.tris[t * 3 + 1]), p2 = P(b, b.tris[t * 3 + 2]);
        if (b.triGlass[t]) {
          // Glass state follows how far the pane has been strained: intact -> cracked -> shattered.
          let strain = 0; const pts = [p0, p1, p2];
          for (let e = 0; e < 3; e++) strain = Math.max(strain, Math.abs(len(sub(pts[e], pts[(e + 1) % 3])) / b.rest[t * 3 + e] - 1));
          const st = b.glassState[t];
          if (st < 2 && strain > 0.06) { b.glassState[t] = 2; sound.glass(); crackNeighbours(b, t); }
          else if (st < 1 && strain > 0.02) { b.glassState[t] = 1; sound.crack(); }
          if (b.glassState[t] === 2 || hideSkin) continue;
          B.glass.tri(p0, p1, p2, b.glassState[t] ? [0.86, 0.9, 0.92, 0.72] : [0.35, 0.47, 0.55, 0.38]);
          continue;
        }
        if (hideSkin || (hideHood && b.parts[b.triPart[t]] === 'hood')) continue;
        B.solid.tri(p0, p1, p2, b.cols[t]);
        if (wantShadow) B.shadow.tri(drop(p0), drop(p1), drop(p2), shadowCol);
      }
    }
    if (showBeams || hideSkin) for (let i = 0; i < b.beams.length; i += 2) B.lines.line(P(b, b.beams[i]), P(b, b.beams[i + 1]), [0.25, 0.8, 1, 1]);
    if (!b.car) continue;
    if (lod < 2 && RACING_CARS.has(b.car)) drawRoofFlaps(b, frame[b.flapOff] || 0);
    if (lod > 0) {
      // simple wheels, no engine bay or cockpit detail
      emitWheelEffects(b, wi);
      for (let k = 0; k < 4; k++, wi += 6) {
        const w = b.wheels[k], pi = P(b, w.i), po = P(b, w.o), axis = norm(sub(po, pi));
        let u = cross(axis, [0, 1, 0]); u = len(u) < 0.05 ? [1, 0, 0] : norm(u);
        const t = tyreState(frame[wi + 2], frame[wi + 3]), rimCol = [...(b.rimColor || [0.5, 0.5, 0.52]), 1];
        const r = t.gone ? w.rim * (t.broken ? 0.6 : 1) : w.r - (w.r - w.rim) * 0.7 * (1 - t.pressure);
        cylinder(B.solid, lerp3(pi, po, 0.5), axis, u, r, (w.w || 0.2) * 0.5, lod === 2 ? 6 : 10, t.gone ? rimCol : [0.06, 0.06, 0.07, 1], rimCol, rimCol);
      }
      lap('b.wheelsFar');
      continue;
    }

    // the engine is drawn on its own eight nodes (it shakes, shifts and tears loose with them)
    const e = b.engine.map(i => P(b, i));
    drawEngine(b, e);
    const r = b.radiator.map(i => P(b, i));
    B.solid.mt = MT.core;
    B.solid.quad(r[0], r[1], r[3], r[2], [0.1, 0.1, 0.11, 1]);
    const cf = carFrame(b);
    // what hangs under the floor shows up close, or further off when the car lies on its side or its roof
    if (near || cf.up[1] < 0.5) { B.solid.mt = MT.under; drawUnderbody(b); }
    B.solid.mt = MT.plastic;

    emitWheelEffects(b, wi);
    for (let k = 0; k < 4; k++, wi += 6) {
      const w = b.wheels[k], pi = P(b, w.i), po = P(b, w.o);
      let axis = norm(sub(po, pi));
      // steered about the car's own up axis (not the world's): right on a banked oval, on a slope, in a roll
      const steer = frame[wi + 1], cs = Math.cos(steer), sn = Math.sin(steer), ku = cf.up, kv = dot(ku, axis), kx = cross(ku, axis);
      axis = norm([axis[0] * cs + kx[0] * sn + ku[0] * kv * (1 - cs), axis[1] * cs + kx[1] * sn + ku[1] * kv * (1 - cs), axis[2] * cs + kx[2] * sn + ku[2] * kv * (1 - cs)]);
      let u = norm(cross(axis, [0, 1, 0])); if (len(cross(axis, [0, 1, 0])) < 0.05) u = [1, 0, 0];
      const v = cross(axis, u), ang = frame[wi] * (w.left ? 1 : -1);
      const u2 = add(mul(u, Math.cos(ang)), mul(v, Math.sin(ang)));
      const centre = lerp3(pi, po, 0.5), t = tyreState(frame[wi + 2], frame[wi + 3]);
      drawWheelFast(b, w, centre, axis, u2, t, k, u, cf, b.player ? 36 : 22);
      if (wantShadow) box(B.shadow, drop(centre), [(w.w || 0.2) * 0.6, 0.001, w.r * 0.9], cross(axis, [0, 1, 0]), shadowCol);
    }
    // bumpers are separate parts with their own nodes: when the brackets break they really come off
    if (!(screen === 'garage' && garageView === 'frame' && b.player)) b.bumpers.forEach((nodes, end) => {
      const q = nodes.map(i => P(b, i)), out = norm(cross(sub(q[2], q[0]), sub(q[3], q[0])));
      const dir = mul(out, (dot(out, sub(q[1], lerp3(q[0], q[2], 0.5))) >= 0 ? 1 : -1) * 0.07);
      if (wantShadow) for (let k = 0; k < 2; k++) B.shadow.quad(drop(q[k]), drop(q[k + 1]), drop(add(q[k + 1], dir)), drop(add(q[k], dir)), shadowCol);
      drawBumper(b, q, dir, end === 0);
      B.solid.mt = [0.45, 0, 0.3, 1];
      // the plate sits on the middle of the cover, which bows out a little further than the nodes
      if (b.plate) drawPlate(b.plate, q, mul(dir, 1.13));
      B.solid.mt = MT.plastic;
    });
    if (near) { drawControls(b, cf); if (b.player || near) drawOccupant(b, cf); }
    lap(b.player ? 'b.extrasPlayer' : 'b.extrasNear');
  }
  if (onFoot && header) drawWalker(now);
  drawRecovery(now);
}
// light snow falling round the camera on the winter map: each flake on its own slow, swaying path down through a box
// that moves with the camera (wrapping round), a small soft quad facing the view
function drawSnowfall(now) {
  const t = now / 1000, f = norm(sub(camTarget, camPos)), r = norm(cross(f, [0, 1, 0])), u = cross(r, f), col = [0.95, 0.96, 1, 0.85];
  const box3 = 26, wrap = (v, c) => c + ((((v - c) % box3) + box3 * 1.5) % box3) - box3 / 2;
  for (let i = 0; i < 350; i++) {
    const a = Math.sin(i * 12.9898) * 43758.5453, b = Math.sin(i * 78.233) * 12543.123, c = Math.sin(i * 39.425) * 24634.6345;
    const fx = a - Math.floor(a), fy = b - Math.floor(b), fz = c - Math.floor(c);
    const x = wrap(fx * 400 + Math.sin(t * 0.6 + i) * 0.6 + t * 0.4, camPos[0]), z = wrap(fz * 400 + Math.cos(t * 0.5 + i) * 0.6, camPos[2]);
    const y = camPos[1] + box3 / 2 - ((fy * box3 + t * 1.1) % box3);
    const p = [x, y, z], sz = 0.025 + 0.02 * fx;
    B.unlit.quad(add(p, add(mul(r, -sz), mul(u, -sz))), add(p, add(mul(r, sz), mul(u, -sz))), add(p, add(mul(r, sz), mul(u, sz))), add(p, add(mul(r, -sz), mul(u, sz))), col);
  }
}
// the recovery tool's car: a pulsing ring round it on the ground and the crane's cable from the hook down to its roof
function drawRecovery(now) {
  if (!header || header[37] < 0) return;
  const b = scene.bodies[header[37] | 0];
  if (!b || !b.car) return;
  const cf = carFrame(b), mid = lerp3(cf.pr, cf.pf, 0.5), hook = [header[38], header[39] + 2.2, header[40]];
  const pulse = 0.5 + 0.5 * Math.sin(now / 180), col = header[41] === 2 ? [0.3, 0.9, 0.5, 1] : [1, 0.75 - 0.3 * pulse, 0.1, 1];
  const roof = add(mid, mul(cf.up, 1.1)), ground = MapView.active ? MapView.heightAt(mid[0], mid[2]) : 0, R = cf.L * 0.9 + 0.6;
  let prev = null;
  for (let k = 0; k <= 40; k++) {
    const a = k / 40 * Math.PI * 2, p = [mid[0] + Math.cos(a) * R, ground + 0.05, mid[2] + Math.sin(a) * R];
    if (prev) B.lines.line(prev, p, col);
    prev = p;
  }
  B.lines.line(hook, roof, [0.85, 0.85, 0.85, 1]);
  B.solid.mt = MT.steel; box(B.solid, roof, [0.06, 0.06, 0.06], cf.f, [0.8, 0.6, 0.1, 1]); B.solid.mt = MT.plastic;
}

// ---------------------------------------------------------------- the driver on foot
// An oriented box: centre, three unit axes, half sizes.
function obox(batch, c, ax, ay, az, h, col) {
  const p = (sx, sy, sz) => add(c, add(add(mul(ax, sx * h[0]), mul(ay, sy * h[1])), mul(az, sz * h[2])));
  const f = [[-1, -1, -1], [1, -1, -1], [1, 1, -1], [-1, 1, -1], [-1, -1, 1], [1, -1, 1], [1, 1, 1], [-1, 1, 1]].map(v => p(v[0], v[1], v[2]));
  [[0, 1, 2, 3], [5, 4, 7, 6], [4, 0, 3, 7], [1, 5, 6, 2], [3, 2, 6, 7], [4, 5, 1, 0]].forEach(q => batch.quad(f[q[0]], f[q[1]], f[q[2]], f[q[3]], col));
}
let lastWalkT = 0;
// The player on foot, dressed for where they are: a racing suit and a full-face helmet at the race track (or with a
// racing car), everyday clothes in town - jeans and a light jacket in Japan, a shirt and chinos in Italy, a parka, hat
// and scarf in the Russian winter, a light linen shirt and sunglasses in the Gulf, a work polo on the test grounds.
// The face has eyes and brows and nothing else: no beard or moustache unless chosen. Four looks (skin, hair) in Settings.
const LOOKS = [
  { skin: [0.86, 0.68, 0.55, 1], hair: [0.18, 0.12, 0.08, 1] },
  { skin: [0.62, 0.45, 0.33, 1], hair: [0.06, 0.05, 0.05, 1] },
  { skin: [0.93, 0.78, 0.66, 1], hair: [0.72, 0.56, 0.32, 1] },
  { skin: [0.42, 0.29, 0.21, 1], hair: [0.04, 0.04, 0.04, 1] },
];
function outfitFor() {
  const racing = MapView.racetrack || (scene && scene.player && RACING_CARS.has(scene.player.car));
  if (racing) return 'racing';
  const r = MapView.region;
  return r === 'jp' ? 'jp' : r === 'it' ? 'it' : r === 'ru' ? 'winter' : r === 'ae' ? 'gulf' : MapView.active ? 'it' : 'work';
}
const OUTFITS = {
  racing: null,
  jp: { legs: [0.16, 0.22, 0.36, 1], top: [0.55, 0.56, 0.5, 1], inner: [0.92, 0.92, 0.9, 1], shoes: [0.9, 0.9, 0.9, 1], jacket: true },
  it: { legs: [0.72, 0.64, 0.5, 1], top: [0.32, 0.45, 0.62, 1], inner: [0.32, 0.45, 0.62, 1], shoes: [0.32, 0.2, 0.12, 1] },
  winter: { legs: [0.12, 0.12, 0.14, 1], top: [0.2, 0.26, 0.2, 1], inner: [0.2, 0.26, 0.2, 1], shoes: [0.1, 0.08, 0.07, 1], parka: true, hat: [0.55, 0.1, 0.1, 1], scarf: [0.75, 0.72, 0.65, 1], gloves: [0.08, 0.08, 0.09, 1] },
  gulf: { legs: [0.86, 0.83, 0.76, 1], top: [0.95, 0.95, 0.93, 1], inner: [0.95, 0.95, 0.93, 1], shoes: [0.55, 0.42, 0.3, 1], shades: true },
  work: { legs: [0.2, 0.22, 0.26, 1], top: [0.12, 0.28, 0.5, 1], inner: [0.12, 0.28, 0.5, 1], shoes: [0.1, 0.1, 0.1, 1] },
};
let landClock = 0, wasAir = false;
function drawWalker(now) {
  const feet = [header[24], header[25], header[26]], yaw = footCam === 1 ? walkYaw : header[27], speed = header[28], knocked = header[23] === 2, air = header[23] === 3;
  const dt = Math.min(0.1, (now - (lastWalkT || now)) / 1000); lastWalkT = now;
  walkPhase += dt * speed * 4.4;
  // touching down after a jump or a drop: a short crouch that takes up the landing
  if (wasAir && !air) landClock = 0.2;
  wasAir = air; landClock = Math.max(0, landClock - dt);
  if (footCam === 1 && screen === 'hud' && camMode !== 2) return;          // first person: no body in front of the eyes
  let f = [Math.sin(yaw), 0, Math.cos(yaw)], u = [0, 1, 0], r = [f[2], 0, -f[0]];
  let o = feet;
  if (knocked) { const lie = [f[0], 0, f[2]]; u = lie; f = [0, -1, 0]; r = norm(cross(u, f)); o = add(feet, [0, 0.16, 0]); }   // lying on the ground
  const look = LOOKS[clamp(S.look | 0, 0, LOOKS.length - 1)], skin = look.skin, dark = [0.07, 0.07, 0.08, 1];
  const kind = outfitFor(), lv = S.livery, of = OUTFITS[kind];
  const suit = lv.c1.concat(1), trim = lv.c2.concat(1);
  const legs = of ? of.legs : suit, top = of ? of.top : suit, shoes = of ? of.shoes : dark, hands = of ? (of.gloves || skin) : [0.05, 0.05, 0.06, 1];
  // pose: walking swing; in the air knees up and arms forward; landing, a crouch
  const crouch = landClock > 0 ? Math.sin(landClock / 0.2 * Math.PI) * 0.12 : 0, drop = crouch + (air ? 0 : 0);
  const at = (x, y, z) => add(o, add(add(mul(r, x), mul(u, y - drop)), mul(f, z)));
  const swing = air ? 0 : Math.sin(walkPhase) * Math.min(1, speed / 1.6) * (knocked ? 0 : 0.62);
  const limb = (topP, ang, length, half, col, foot) => {
    const dir = add(mul(u, -Math.cos(ang)), mul(f, Math.sin(ang))), ax = norm(cross(dir, r));
    obox(B.solid, add(topP, mul(dir, length / 2)), r, mul(dir, -1), ax, [half[0], length / 2, half[1]], col);
    if (foot) obox(B.solid, add(add(topP, mul(dir, length)), mul(f, 0.06)), r, u, f, [0.06, 0.04, 0.13], shoes);
  };
  // legs: thigh and shin, the knee bent when crouching or tucked in the air
  for (const side of [-1, 1]) {
    const hip = at(side * 0.095, 0.92, 0), bend = air ? 0.9 : crouch * 5, a1 = swing * side + bend * 0.5, a2 = swing * side - bend * 0.5;
    const d1 = add(mul(u, -Math.cos(a1)), mul(f, Math.sin(a1))), knee = add(hip, mul(d1, 0.44));
    limb(hip, a1, 0.44, [0.07, 0.08], legs, false);
    limb(knee, a2, 0.44 - (air ? 0.02 : 0), [0.065, 0.075], legs, true);
  }
  obox(B.solid, at(0, 0.98, 0), r, u, f, [0.17, 0.09, 0.105], legs);                                      // hips
  if (kind === 'racing') obox(B.solid, at(0, 1.05, 0), r, u, f, [0.175, 0.025, 0.11], trim);             // belt of the suit
  obox(B.solid, at(0, 1.2, 0), r, u, f, [0.165, 0.13, 0.1], top);                                         // waist
  obox(B.solid, at(0, 1.39, 0), r, u, f, [0.2, 0.08, 0.115], top);                                        // chest and shoulders
  if (kind === 'racing') {
    for (const side of [-1, 1]) obox(B.solid, at(side * 0.12, 1.3, 0), r, u, f, [0.025, 0.19, 0.117], trim);
    obox(B.solid, at(0.07, 1.36, 0.118), r, u, f, [0.055, 0.03, 0.004], [0.96, 0.96, 0.96, 1]);           // sponsor patch
  } else if (of.jacket) {
    // an open jacket over a T-shirt: the shirt shows down the middle, the jacket's two fronts either side
    obox(B.solid, at(0, 1.29, 0.104), r, u, f, [0.06, 0.2, 0.004], of.inner);
    for (const side of [-1, 1]) obox(B.solid, at(side * 0.11, 1.29, 0.106), r, u, f, [0.05, 0.2, 0.004], shade4(top, 0.85));
  } else if (of.parka) {
    obox(B.solid, at(0, 1.1, 0), r, u, f, [0.19, 0.14, 0.125], top);                                      // the parka's long hem
    obox(B.solid, at(0, 1.3, 0.122), r, u, f, [0.012, 0.22, 0.004], [0.55, 0.55, 0.52, 1]);                // its zip
  } else if (kind === 'it' || kind === 'gulf') {
    obox(B.solid, at(0, 1.45, 0.112), r, u, f, [0.05, 0.03, 0.006], shade4(top, 0.8));                     // the collar
    for (let k = 0; k < 3; k++) obox(B.solid, at(0, 1.36 - k * 0.09, 0.117), r, u, f, [0.007, 0.007, 0.003], [0.9, 0.9, 0.88, 1]);   // buttons
  }
  for (const side of [-1, 1]) {
    // arms swing against the legs (forward and up in a jump); hands, or gloves, at the ends
    const sh = at(side * 0.245, 1.45, 0), a = air ? 1.1 : -swing * side * 0.8, dir = add(mul(u, -Math.cos(a)), mul(f, Math.sin(a)));
    limb(sh, a, 0.56, [0.055, 0.06], top, false);
    obox(B.solid, add(sh, mul(dir, 0.6)), r, mul(dir, -1), norm(cross(dir, r)), [0.04, 0.05, 0.045], hands);
  }
  obox(B.solid, at(0, 1.53, 0), r, u, f, [0.05, 0.04, 0.05], skin);                                      // neck
  if (kind === 'racing') {
    // a full-face helmet: one shell (the chin bar is part of it, in the helmet's own colour), the visor across the eyes
    cylinder(B.solid, at(0, 1.68, 0), u, r, 0.125, 0.11, 14, trim, trim, trim);
    cylinder(B.solid, at(0, 1.8, 0), u, r, 0.1, 0.025, 14, trim, trim, trim);
    obox(B.solid, at(0, 1.6, 0.06), r, u, f, [0.105, 0.05, 0.065], trim);
    obox(B.solid, at(0, 1.69, 0.105), r, u, f, [0.095, 0.035, 0.03], dark);
    return;
  }
  // the head: face, ears, hair; eyes and brows on the face; nothing on the upper lip
  obox(B.solid, at(0, 1.67, 0.005), r, u, f, [0.085, 0.11, 0.1], skin);
  for (const side of [-1, 1]) {
    obox(B.solid, at(side * 0.088, 1.67, -0.005), r, u, f, [0.008, 0.025, 0.02], skin);                     // ears
    obox(B.solid, at(side * 0.033, 1.695, 0.102), r, u, f, [0.012, 0.008, 0.003], [0.08, 0.06, 0.05, 1]);  // eyes
    obox(B.solid, at(side * 0.033, 1.718, 0.102), r, u, f, [0.018, 0.004, 0.003], shade4(look.hair, 0.9)); // brows
  }
  obox(B.solid, at(0, 1.665, 0.106), r, u, f, [0.012, 0.022, 0.008], shade4(skin, 0.94));                // nose
  if (of.hat) {
    obox(B.solid, at(0, 1.79, -0.005), r, u, f, [0.095, 0.05, 0.108], of.hat);                             // a knitted hat
    obox(B.solid, at(0, 1.54, 0.01), r, u, f, [0.075, 0.03, 0.075], of.scarf);                             // the scarf
  } else {
    obox(B.solid, at(0, 1.775, -0.01), r, u, f, [0.09, 0.035, 0.105], look.hair);                          // hair: top
    obox(B.solid, at(0, 1.69, -0.085), r, u, f, [0.088, 0.075, 0.03], look.hair);                          // and back
  }
  if (of.shades) obox(B.solid, at(0, 1.695, 0.106), r, u, f, [0.07, 0.016, 0.004], [0.04, 0.04, 0.05, 1]);   // sunglasses
}
// ---------------------------------------------------------------- the person (or the dummy) in the driver's seat
// A seated figure built on the car's own interior points: the driver's eye, the steering wheel's hub, the floor. It is
// carried by the body (dents and all), so it can not float out of the seat or be left behind when the car is damaged.
// The upper body hangs on a spring and damper from the hips: it leans into a corner, rocks back under acceleration and
// is thrown forward against the belt when the car stops hard. The crash tests carry a crash-test dummy, yellow with the
// black-and-yellow targets on its head and knees; elsewhere the player sits there in the clothes of the place.
const CRASH_TESTS = new Set(['frontal_wall', 'angled_wall_30', 'offset_barrier', 'corner_impact', 'pole', 'side_impact', 'rear_impact', 'head_on', 'drop', 'roof_crush']);
function drawOccupant(b, cf) {
  if (!b.vis || !b.vis.ready || b.vis.anchors.length < 2) return;
  if (b.player && (onFoot || passenger || (camMode === 1 && screen === 'hud'))) return;   // you are the driver, or out of the car
  const dummy = scene && CRASH_TESTS.has(scene.scenario);
  const eye = anchor(b, 0), hub = anchor(b, 1), r = cf.right, u = cf.up, f = cf.f;
  // the body's own sway: the car's acceleration, followed by a damped spring (in the car's frame)
  const now = performance.now(), st = b.occ || (b.occ = { v: null, t: now, x: [0, 0, 0], vx: [0, 0, 0] });
  const mid = lerp3(cf.pr, cf.pf, 0.5), dt = Math.min(0.05, Math.max(1e-3, (now - st.t) / 1000));
  if (st.v) {
    const vel = mul(sub(mid, st.p), 1 / dt), acc = mul(sub(vel, st.v), 1 / dt);
    const a = [dot(acc, r), dot(acc, u), dot(acc, f)];
    for (let k = 0; k < 3; k++) {
      // the body is pushed opposite to the car's acceleration; the belt and the seat hold it to about 25 cm forward
      const force = -a[k] * 0.012 - st.x[k] * 60 - st.vx[k] * 9;
      st.vx[k] += force * dt; st.x[k] = clamp(st.x[k] + st.vx[k] * dt, k === 2 ? -0.06 : -0.12, k === 2 ? 0.25 : 0.12);
    }
    st.v = vel;
  } else st.v = [0, 0, 0];
  st.p = mid; st.t = now;
  const sway = add(add(mul(r, st.x[0]), mul(u, st.x[1] * 0.3)), mul(f, st.x[2]));
  const P = (x, y, z) => add(eye, add(add(mul(r, x), mul(u, y)), mul(f, z)));
  // joints, from the eye down (the seat's own geometry fixes them relative to it)
  const head = add(P(0, 0.02, -0.07), sway), neck = add(P(0, -0.13, -0.1), mul(sway, 0.8));
  const sho = side => add(P(side * 0.19, -0.24, -0.12), mul(sway, 0.7)), hip = side => P(side * 0.1, -0.66, -0.12);
  const knee = side => P(side * 0.12, -0.6, 0.34), foot = side => P(side * 0.11, -0.95, 0.52);
  const hand = side => add(hub, add(mul(r, side * 0.16), mul(u, 0.04)));
  const elbow = side => lerp3(add(sho(side), mul(u, -0.2)), hand(side), 0.45);
  const seg = (a, c, w, col) => { const d = sub(c, a), l = len(d); if (l < 1e-3) return; const ax = mul(d, 1 / l); let x = norm(cross(ax, f)); if (len(cross(ax, f)) < 0.1) x = r; obox(B.solid, lerp3(a, c, 0.5), x, ax, norm(cross(x, ax)), [w, l / 2, w], col); };
  const look = LOOKS[clamp(S.look | 0, 0, LOOKS.length - 1)];
  const of = dummy ? null : OUTFITS[outfitFor()] || OUTFITS.it;
  const body = dummy ? [0.95, 0.76, 0.2, 1] : outfitFor() === 'racing' ? S.livery.c1.concat(1) : of.top, legs = dummy ? [0.95, 0.76, 0.2, 1] : outfitFor() === 'racing' ? S.livery.c1.concat(1) : of.legs;
  const skin = dummy ? [0.95, 0.76, 0.2, 1] : look.skin, joint = dummy ? [0.08, 0.08, 0.09, 1] : body;
  B.solid.mt = dummy ? MT.satin : MT.fabric;
  for (const s of [-1, 1]) {
    seg(hip(s), knee(s), 0.07, legs); seg(knee(s), foot(s), 0.055, legs);
    seg(sho(s), elbow(s), 0.05, body); seg(elbow(s), hand(s), 0.042, dummy ? skin : body);
    obox(B.solid, hand(s), r, u, f, [0.035, 0.04, 0.04], dummy ? joint : skin);
    obox(B.solid, foot(s), r, u, f, [0.05, 0.04, 0.1], dummy ? joint : of && of.shoes || [0.05, 0.05, 0.06, 1]);
    if (dummy) obox(B.solid, knee(s), r, u, f, [0.06, 0.06, 0.06], joint);
  }
  const pelvis = lerp3(hip(-1), hip(1), 0.5), chest = lerp3(sho(-1), sho(1), 0.5);
  seg(pelvis, add(chest, mul(u, -0.04)), 0.16, body);                                   // torso
  obox(B.solid, chest, r, u, f, [0.2, 0.07, 0.1], body);                                // shoulders
  seg(neck, add(head, mul(u, -0.06)), 0.045, dummy ? joint : skin);
  obox(B.solid, head, r, u, f, [0.085, 0.11, 0.1], skin);
  if (dummy) {
    // the calibration targets: black and yellow quarters on the side of the head and on the knees
    for (const s of [-1, 1]) {
      const c = add(head, mul(r, s * 0.087));
      obox(B.solid, add(c, add(mul(u, 0.025), mul(f, 0.025))), r, u, f, [0.004, 0.025, 0.025], [0.05, 0.05, 0.05, 1]);
      obox(B.solid, add(c, add(mul(u, -0.025), mul(f, -0.025))), r, u, f, [0.004, 0.025, 0.025], [0.05, 0.05, 0.05, 1]);
    }
    obox(B.solid, add(chest, mul(f, 0.101)), r, u, f, [0.08, 0.05, 0.003], [0.05, 0.05, 0.05, 1]);   // the chest plate
  } else if (outfitFor() === 'racing') {
    const t = S.livery.c2.concat(1);
    obox(B.solid, add(head, mul(u, 0.01)), r, u, f, [0.105, 0.12, 0.11], t);              // helmet
    obox(B.solid, add(head, add(mul(f, 0.1), mul(u, 0.02))), r, u, f, [0.09, 0.03, 0.02], [0.06, 0.06, 0.07, 1]);
  } else {
    obox(B.solid, add(head, add(mul(u, 0.1), mul(f, -0.01))), r, u, f, [0.09, 0.03, 0.1], of.hat || look.hair);
    for (const s of [-1, 1]) obox(B.solid, add(head, add(add(mul(r, s * 0.033), mul(u, 0.025)), mul(f, 0.1))), r, u, f, [0.012, 0.008, 0.003], [0.08, 0.06, 0.05, 1]);
  }
  B.solid.mt = MT.plastic;
}
const shade4 = (c, k) => [c[0] * k, c[1] * k, c[2] * k, c[3] === undefined ? 1 : c[3]];
const walkerHead = () => [header[24], header[25] + 1.66, header[26]];

// ---------------------------------------------------------------- bumpers
// A bumper cover over its six nodes (two rows of three): a rounded top edge, a painted face with a black rubbing strip,
// a black textured lower lip, and closed ends. Painted in the body colour on road cars, chrome on the old pickup.
// height share from the lower row to the upper one, how far out (share of the bumper's depth), and what the band is
const BUMPER_PROFILE = [[0, 0, 1], [0, 0.62, 1], [0.04, 0.84, 1], [0.13, 0.9, 1], [0.15, 0.95, 0], [0.5, 1, 0], [0.74, 0.99, 0], [0.76, 1.06, 2], [0.86, 1.06, 2], [0.88, 0.98, 0], [0.96, 0.86, 0], [1, 0.55, 0], [1, 0, 0]];
function drawBumper(b, q, dir, front) {
  const chrome = b.car === 'pickup', steel = b.car === 'tow_truck';
  const paint = chrome ? [0.78, 0.79, 0.8, 1] : steel ? [0.08, 0.08, 0.085, 1] : [...b.color, 1];
  const lip = [0.035, 0.035, 0.038, 1], strip = [0.02, 0.02, 0.022, 1];
  const strips = !b.racing && !chrome && !steel;
  const W = 10, rows = BUMPER_PROFILE.length;
  // across the car: through the three nodes of each row, a little rounder in the middle
  const across = (row, s) => s < 0.5 ? lerp3(q[row], q[row + 1], s * 2) : lerp3(q[row + 1], q[row + 2], (s - 0.5) * 2);
  const g = [];
  for (let i = 0; i <= W; i++) {
    const s = i / W, lo = across(0, s), hi = across(3, s), bow = 1 + 0.12 * Math.sin(s * Math.PI);
    g.push(BUMPER_PROFILE.map(([h, e, k]) => add(lerp3(lo, hi, h), mul(dir, e * bow * (k === 2 && !strips ? 0.93 : 1)))));
  }
  const colAt = j => { const k = BUMPER_PROFILE[j][2], k1 = BUMPER_PROFILE[j + 1][2]; return k === 1 && k1 === 1 ? lip : k === 2 && k1 === 2 && strips ? strip : paint; };
  const mtAt = j => { const c = colAt(j); return c === lip ? [0.75, 0, 0, 1] : c === strip ? MT.rubber : chrome ? MT.chrome : steel ? MT.painted : PAINT[b.car] || [0.3, 0.05, 1, 1]; };
  // smooth normals over the cover (rows do not wrap)
  const nrm = (i, j) => norm(cross(sub(g[Math.min(W, i + 1)][j], g[Math.max(0, i - 1)][j]), sub(g[i][Math.min(rows - 1, j + 1)], g[i][Math.max(0, j - 1)])));
  for (let j = 0; j + 1 < rows; j++) {
    B.solid.mt = mtAt(j);
    const col = colAt(j);
    for (let i = 0; i < W; i++) B.solid.quadN(g[i][j], g[i + 1][j], g[i + 1][j + 1], g[i][j + 1], nrm(i, j), nrm(i + 1, j), nrm(i + 1, j + 1), nrm(i, j + 1), col);
  }
  // closed ends
  B.solid.mt = chrome ? MT.chrome : PAINT[b.car] || MT.painted;
  for (const i of [0, W]) for (let j = 0; j + 1 < rows; j++) {
    const base = j < rows / 2 ? g[i][0] : g[i][rows - 1];
    B.solid.tri(base, g[i][j], g[i][j + 1], paint);
  }
  B.solid.mt = MT.plastic;
}

// ---------------------------------------------------------------- number plates
// 5 x 7 pixel font: each glyph is 7 rows of 5 bits
const FONT = {
  '0': [14, 17, 19, 21, 25, 17, 14], '1': [4, 12, 4, 4, 4, 4, 14], '2': [14, 17, 1, 2, 4, 8, 31], '3': [31, 2, 4, 2, 1, 17, 14], '4': [2, 6, 10, 18, 31, 2, 2],
  '5': [31, 16, 30, 1, 1, 17, 14], '6': [6, 8, 16, 30, 17, 17, 14], '7': [31, 1, 2, 4, 8, 8, 8], '8': [14, 17, 17, 14, 17, 17, 14], '9': [14, 17, 17, 15, 1, 2, 12],
  A: [14, 17, 17, 31, 17, 17, 17], B: [30, 17, 17, 30, 17, 17, 30], C: [14, 17, 16, 16, 16, 17, 14], D: [28, 18, 17, 17, 17, 18, 28], E: [31, 16, 16, 30, 16, 16, 31],
  F: [31, 16, 16, 30, 16, 16, 16], G: [14, 17, 16, 23, 17, 17, 15], H: [17, 17, 17, 31, 17, 17, 17], J: [7, 2, 2, 2, 2, 18, 12], K: [17, 18, 20, 24, 20, 18, 17],
  L: [16, 16, 16, 16, 16, 16, 31], M: [17, 27, 21, 21, 17, 17, 17], N: [17, 17, 25, 21, 19, 17, 17], P: [30, 17, 17, 30, 16, 16, 16], R: [30, 17, 17, 30, 20, 18, 17],
  S: [15, 16, 16, 14, 1, 1, 30], T: [31, 4, 4, 4, 4, 4, 4], V: [17, 17, 17, 17, 17, 10, 4], W: [17, 17, 17, 21, 21, 21, 10], X: [17, 17, 10, 4, 10, 17, 17],
  Y: [17, 17, 10, 4, 4, 4, 4], Z: [31, 1, 2, 4, 8, 16, 31], I: [14, 4, 4, 4, 4, 4, 14],
};
// The plate is screwed to the bumper: it is laid out on the bumper's own physics nodes, so it bends and comes off with it.
function drawPlate(text, q, dir) {
  const out = norm(dir), centre = add(lerp3(q[1], q[4], 0.5), mul(out, len(dir) + 0.004));
  const up = norm(sub(q[4], q[1])), across = norm(cross(out, up));   // reads left to right for someone facing the plate
  const W = 0.26, H = 0.056;
  const P = (x, y, lift) => add(add(add(centre, mul(across, x)), mul(up, y)), mul(out, lift));
  B.solid.quad(P(-W, -H, 0), P(W, -H, 0), P(W, H, 0), P(-W, H, 0), [0.93, 0.93, 0.9, 1]);
  B.solid.quad(P(-W, -H, 0.002), P(-W + 0.045, -H, 0.002), P(-W + 0.045, H, 0.002), P(-W, H, 0.002), [0.1, 0.25, 0.65, 1]);   // EU strip
  B.solid.quad(P(W - 0.045, -H, 0.002), P(W, -H, 0.002), P(W, H, 0.002), P(W - 0.045, H, 0.002), [0.1, 0.25, 0.65, 1]);
  const px = 0.0074, py = 0.0105, total = text.length * 6 * px, x0 = -total / 2 + 0.006, ink = [0.05, 0.05, 0.06, 1];
  for (let c = 0; c < text.length; c++) {
    const g = FONT[text[c]];
    if (!g) continue;
    for (let row = 0; row < 7; row++) for (let col = 0; col < 5; col++) {
      if (!(g[row] & (16 >> col))) continue;
      const x = x0 + (c * 6 + col) * px, y = (3.5 - row) * py;
      B.solid.quad(P(x, y - py, 0.003), P(x + px, y - py, 0.003), P(x + px, y, 0.003), P(x, y, 0.003), ink);
    }
  }
}

// Shadows fall on the ground under each car: the flat floor, or on a map the plane the wheels stand on.
const SH = { px: 0, py: 0, pz: 0, nx: 0, ny: 1, nz: 0 };
function shadowPlaneFor(b) {
  SH.px = 0; SH.py = 0; SH.pz = 0; SH.nx = 0; SH.ny = 1; SH.nz = 0;
  if (!scene.map || !b.car || !frame) return;
  const cf = carFrame(b);
  let x = 0, y = 0, z = 0;
  for (const w of b.wheels) { const p = lerp3(P(b, w.i), P(b, w.o), 0.5); x += p[0] - cf.up[0] * w.r; y += p[1] - cf.up[1] * w.r; z += p[2] - cf.up[2] * w.r; }
  x /= 4; y /= 4; z /= 4;
  const g = MapView.heightAt(x, z);
  if (y - g > 0.8 && y - g < 3) { SH.px = x; SH.py = g + 0.2; SH.pz = z; return; }   // airborne: fall back to the land below
  SH.px = x; SH.py = y; SH.pz = z; SH.nx = cf.up[0]; SH.ny = cf.up[1]; SH.nz = cf.up[2];
}
function shadowPoint(x, y, z) {
  const k = SUN[0] * SH.nx + SUN[1] * SH.ny + SUN[2] * SH.nz || 1;
  const t = ((x - SH.px) * SH.nx + (y - SH.py) * SH.ny + (z - SH.pz) * SH.nz) / k;
  return [x - SUN[0] * t + SH.nx * 0.025, y - SUN[1] * t + SH.ny * 0.025, z - SUN[2] * t + SH.nz * 0.025];
}

// Clean dents: how far each skin vertex is from where the undamaged car would have it is smoothed over its
// neighbours; differences below a centimetre or two (elastic flexing, tiny knocks) fade out, real dents are kept,
// and big deformations are left exactly as the physics made them. Only the drawing is filtered.
// a fast length of a 3-vector (Math.hypot is several times slower in the hot skinning loops)
const hyp3 = (x, y, z) => Math.sqrt(x * x + y * y + z * z);
const smoothstep = (a, b2, x) => { const t = clamp((x - a) / (b2 - a), 0, 1); return t * t * (3 - 2 * t); };
function smoothDents(b, vis, sp) {
  if (!vis.local || !frame) return;
  const cf = carFrame(b), o = cf.pr, R = cf.right, Uv = cf.up, F = cf.f;
  const n = vis.interior, L = vis.local, d = vis.disp, e = vis.disp2, raw = vis.raw;
  if (!vis.rigid) vis.rigid = new Float32Array(n * 3);
  const rg = vis.rigid;
  // 1. displacement of every skin vertex from where the undamaged car would put it
  for (let i = 0; i < n; i++) {
    const a = L[i * 3], c = L[i * 3 + 1], z = L[i * 3 + 2], k = i * 3;
    rg[k] = o[0] + R[0] * a + Uv[0] * c + F[0] * z; rg[k + 1] = o[1] + R[1] * a + Uv[1] * c + F[1] * z; rg[k + 2] = o[2] + R[2] * a + Uv[2] * c + F[2] * z;
    d[k] = sp[k] - rg[k]; d[k + 1] = sp[k + 1] - rg[k + 1]; d[k + 2] = sp[k + 2] - rg[k + 2];
    raw[i] = hyp3(d[k], d[k + 1], d[k + 2]);
  }
  // 2. two smoothing passes over the neighbours: d -> e -> d
  const A = vis.adj, S = vis.adjStart;
  for (let it = 0; it < 2; it++) {
    const src = it === 0 ? d : e, dst = it === 0 ? e : d;
    for (let i = 0; i < n; i++) {
      const k = i * 3, s0 = S[i], s1 = S[i + 1], m = s1 - s0;
      if (!m) { dst[k] = src[k]; dst[k + 1] = src[k + 1]; dst[k + 2] = src[k + 2]; continue; }
      let x = 0, y = 0, z = 0;
      for (let j = s0; j < s1; j++) { const q = A[j] * 3; x += src[q]; y += src[q + 1]; z += src[q + 2]; }
      dst[k] = src[k] * 0.4 + x / m * 0.6; dst[k + 1] = src[k + 1] * 0.4 + y / m * 0.6; dst[k + 2] = src[k + 2] * 0.4 + z / m * 0.6;
    }
  }
  // 3. small differences fade away, real dents stay smooth, heavy crash damage is drawn exactly as simulated
  for (let i = 0; i < n; i++) {
    const k = i * 3, rawK = raw[i];
    const sm = hyp3(d[k], d[k + 1], d[k + 2]), fade = smoothstep(0.008, 0.025, sm), keep = smoothstep(0.06, 0.15, rawK);
    const rx = sp[k] - rg[k], ry = sp[k + 1] - rg[k + 1], rz = sp[k + 2] - rg[k + 2];   // the simulated displacement
    sp[k] = rg[k] + d[k] * fade * (1 - keep) + rx * keep;
    sp[k + 1] = rg[k + 1] + d[k + 1] * fade * (1 - keep) + ry * keep;
    sp[k + 2] = rg[k + 2] + d[k + 2] * fade * (1 - keep) + rz * keep;
  }
}

// Moves every vertex of the detailed body with the collision triangles it is bound to, then draws it.
// ---------------------------------------------------------------- distant cars: skin once, move rigidly
// Skinning a car (every vertex from the three physics triangles it hangs on) costs about a millisecond. A car 30 m or
// more away is skinned, its vertices kept in the car's own frame, and on the next frames that shape is only carried
// along with the car - one rotation and translation per vertex. As soon as the shape itself changes in the car's frame
// (a dent, a door opening, a panel coming off - watched on a sample of its nodes), and at the latest every 12 frames,
// it is skinned afresh. Wheels, lights and the player's own car are always drawn live.
const CACHED_BATCHES = ['solid', 'carGlass', 'unlit', 'glass', 'lines', 'shadow'];
function rigidOf(b) {
  const f = carFrame(b);
  return { o: f.pr, x: f.right, y: f.up, z: f.f };
}
// the nodes watched for a change of shape: corners of the body shell's own triangles (not the wheel hubs, which move
// with the suspension all the time)
function probeNodes(b) {
  if (b.probeNodes) return b.probeNodes;
  const seen = new Set(), out = [], n = b.tris.length / 3, step = Math.max(1, Math.floor(n / 32));
  for (let t = 0; t < n; t += step) { const i = b.tris[t * 3]; if (!seen.has(i)) { seen.add(i); out.push(i); } }
  return (b.probeNodes = out);
}
const SKIN_STATS = { live: 0, cached: 0 };
function shapeMoved(b, c, fr) {
  const nodes = probeNodes(b);
  for (let j = 0, k = 0; j < nodes.length; j++, k += 3) {
    const o = b.off + nodes[j] * 3, dx = frame[o] - fr.o[0], dy = frame[o + 1] - fr.o[1], dz = frame[o + 2] - fr.o[2];
    const lx = dx * fr.x[0] + dy * fr.x[1] + dz * fr.x[2], ly = dx * fr.y[0] + dy * fr.y[1] + dz * fr.y[2], lz = dx * fr.z[0] + dy * fr.z[1] + dz * fr.z[2];
    const ex = lx - c.probe[k], ey = ly - c.probe[k + 1], ez = lz - c.probe[k + 2];
    if (ex * ex + ey * ey + ez * ez > 0.0004) return true;              // 2 cm
  }
  return false;
}
function drawVisualCached(b, hideHood, wantShadow, shadowCol, drop, lod) {
  const fr = rigidOf(b);
  let c = b.skinCache;
  const lk = lampKey(b);
  if (!c || c.lod !== lod || c.hideHood !== hideHood || c.lamps !== lk || FRAME - c.frame > 12 || shapeMoved(b, c, fr)) {
    const starts = CACHED_BATCHES.map(k => B[k].n);
    drawVisual(b, hideHood, wantShadow, shadowCol, drop, lod);
    SKIN_STATS.live++;
    c = b.skinCache = { lod, hideHood, lamps: lk, frame: FRAME, parts: [], probe: [] };
    for (const i of probeNodes(b)) {
      const o = b.off + i * 3, dx = frame[o] - fr.o[0], dy = frame[o + 1] - fr.o[1], dz = frame[o + 2] - fr.o[2];
      c.probe.push(dx * fr.x[0] + dy * fr.x[1] + dz * fr.x[2], dx * fr.y[0] + dy * fr.y[1] + dz * fr.y[2], dx * fr.z[0] + dy * fr.z[1] + dz * fr.z[2]);
    }
    CACHED_BATCHES.forEach((k, j) => {
      const bt = B[k], n0 = starts[j], n1 = bt.n;
      if (n1 <= n0) return;
      const d = bt.d.slice(n0 * VF, n1 * VF);
      for (let v = 0; v < n1 - n0; v++) {
        const o = v * VF, px = d[o] - fr.o[0], py = d[o + 1] - fr.o[1], pz = d[o + 2] - fr.o[2], nx = d[o + 3], ny = d[o + 4], nz = d[o + 5];
        d[o] = px * fr.x[0] + py * fr.x[1] + pz * fr.x[2]; d[o + 1] = px * fr.y[0] + py * fr.y[1] + pz * fr.y[2]; d[o + 2] = px * fr.z[0] + py * fr.z[1] + pz * fr.z[2];
        d[o + 3] = nx * fr.x[0] + ny * fr.x[1] + nz * fr.x[2]; d[o + 4] = nx * fr.y[0] + ny * fr.y[1] + nz * fr.y[2]; d[o + 5] = nx * fr.z[0] + ny * fr.z[1] + nz * fr.z[2];
      }
      c.parts.push({ k, d, n: n1 - n0 });
    });
    return;
  }
  SKIN_STATS.cached++;
  for (const part of c.parts) {
    const bt = B[part.k];
    while ((bt.n + part.n) * VF > bt.d.length) bt.grow();
    const out = bt.d, src = part.d, base = bt.n * VF;
    out.set(src, base);
    for (let v = 0; v < part.n; v++) {
      const o = base + v * VF, lx = src[v * VF], ly = src[v * VF + 1], lz = src[v * VF + 2], nx = src[v * VF + 3], ny = src[v * VF + 4], nz = src[v * VF + 5];
      out[o] = fr.o[0] + lx * fr.x[0] + ly * fr.y[0] + lz * fr.z[0];
      out[o + 1] = fr.o[1] + lx * fr.x[1] + ly * fr.y[1] + lz * fr.z[1];
      out[o + 2] = fr.o[2] + lx * fr.x[2] + ly * fr.y[2] + lz * fr.z[2];
      out[o + 3] = nx * fr.x[0] + ny * fr.y[0] + nz * fr.z[0];
      out[o + 4] = nx * fr.x[1] + ny * fr.y[1] + nz * fr.z[1];
      out[o + 5] = nx * fr.x[2] + ny * fr.y[2] + nz * fr.z[2];
    }
    bt.n += part.n;
  }
}

// ---------------------------------------------------------------- lamps
// Each lamp of the body mesh (headlamp, tail lamp, indicator, running light; left and right) is one group of emissive
// triangles. A lamp glows only while it is whole: knocked more than 8 cm out of its place in the car's frame, or
// crushed out of shape, it is a broken lens and goes dark (a repair puts it back). The headlight beams at night shine
// from the headlamps themselves - not from a point worked out from the cabin, which sat low under a long or crushed nose.
function lampGroups(vis) {
  if (vis.lampG) return vis.lampG;
  const T = vis.t, groups = [], byKey = new Map(), tri = new Int16Array(vis.nt).fill(-1);
  for (let t = 0; t < vis.nt; t++) {
    const m = vis.m[t];
    if (vis.kind[t] !== 2 || m === 19 || m === 32) continue;
    const ia = T[t * 3] * 3, side = vis.v[ia] + vis.v[T[t * 3 + 1] * 3] + vis.v[T[t * 3 + 2] * 3] >= 0 ? 1 : 0, key = m * 2 + side;
    let g = byKey.get(key);
    if (g === undefined) { g = groups.length; byKey.set(key, g); groups.push({ m, side, verts: new Set() }); }
    for (let k = 0; k < 3; k++) groups[g].verts.add(T[t * 3 + k]);
    tri[t] = g;
  }
  for (const g of groups) g.verts = Int32Array.from(g.verts);
  return (vis.lampG = { groups, tri });
}
function lampState(b, vis, sp) {
  const G = lampGroups(vis), cf = carFrame(b);
  if (!b.lamps || b.lamps.length !== G.groups.length) b.lamps = G.groups.map(g => ({ m: g.m, side: g.side, ok: true, ref: null, loc: [0, 0, 0] }));
  G.groups.forEach((g, j) => {
    const st = b.lamps[j];
    let cx = 0, cy = 0, cz = 0;
    for (const v of g.verts) { cx += sp[v * 3]; cy += sp[v * 3 + 1]; cz += sp[v * 3 + 2]; }
    const n = g.verts.length || 1; cx /= n; cy /= n; cz /= n;
    let spread = 0;
    for (const v of g.verts) spread += hyp3(sp[v * 3] - cx, sp[v * 3 + 1] - cy, sp[v * 3 + 2] - cz);
    spread /= n;
    const d = [cx - cf.pr[0], cy - cf.pr[1], cz - cf.pr[2]];
    const loc = [dot(d, cf.right), dot(d, cf.up), dot(d, cf.f)];
    if (!st.ref) st.ref = { loc, spread };
    const moved = hyp3(loc[0] - st.ref.loc[0], loc[1] - st.ref.loc[1], loc[2] - st.ref.loc[2]), ratio = spread / Math.max(1e-4, st.ref.spread);
    if (moved > 0.08 || ratio < 0.8 || ratio > 1.25) st.ok = false;
    else if (moved < 0.02 && ratio > 0.95 && ratio < 1.05) st.ok = true;
    st.loc = loc;
  });
  return G;
}
// where an intact headlamp of this car is now (world), for the night's headlight beams; null when it has none left
function headlamps(b) {
  if (!b.lamps) return [];
  const cf = carFrame(b), out = [];
  for (const st of b.lamps) if (st.m === 4 && st.ok) out.push(add(cf.pr, add(add(mul(cf.right, st.loc[0]), mul(cf.up, st.loc[1])), mul(cf.f, st.loc[2]))));
  return out;
}

// ---------------------------------------------------------------- glass that breaks the way real glass does
// Every window of a body mesh is one pane (the connected glass triangles), with its own flat frame in the car's rest
// shape: an outline, a normal, a 2-D coordinate for every vertex. The windscreen is laminated: an impact leaves a spider
// web - radial cracks, chords joining them, a crushed white bullseye - and a bent frame sends long stress cracks in from
// the edge; it stays in place. The side and rear windows are tempered: the first crack runs through the whole pane at
// once, turning it into a net of small cubes that hangs for a moment and then falls out, leaving a jagged rim of crumbs
// in the seal and glittering pieces on the road and on the seats. The cracks themselves are drawn by the shader from a
// few numbers per pane (impact points, sizes, the pane's outline), so they stay sharp however close you look.
const PANES = { W: 24, H: 256, tex: null, data: null, free: [], dirty: false };
(() => {
  PANES.data = new Float32Array(PANES.W * PANES.H * 4);
  for (let i = PANES.H - 1; i >= 0; i--) PANES.free.push(i);
  PANES.tex = gl.createTexture();
  gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, PANES.tex);
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, PANES.W, PANES.H, 0, gl.RGBA, gl.FLOAT, PANES.data);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
  gl.activeTexture(gl.TEXTURE0);
})();
function panesUpload() {
  if (!PANES.dirty) return;
  gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, PANES.tex);
  gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, PANES.W, PANES.H, gl.RGBA, gl.FLOAT, PANES.data);
  gl.activeTexture(gl.TEXTURE0);
  PANES.dirty = false;
}
// the panes of a body mesh (shared by every car with that mesh): triangles, vertices, frame, outline, kind
function buildPanes(vis) {
  if (vis.panes) return vis.panes;
  const T = vis.t, V = vis.v, nt = vis.nt, parent = new Int32Array(vis.nv);
  for (let i = 0; i < vis.nv; i++) parent[i] = i;
  const find = i => { while (parent[i] !== i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; };
  const join = (a, b) => { a = find(a); b = find(b); if (a !== b) parent[b] = a; };
  const glass = [];
  for (let t = 0; t < nt; t++) if (vis.m[t] === 1 && T[t * 3] < vis.interior && !(vis.net && vis.net.has[t])) { glass.push(t); join(T[t * 3], T[t * 3 + 1]); join(T[t * 3], T[t * 3 + 2]); }
  const byRoot = new Map();
  for (const t of glass) { const r = find(T[t * 3]); if (!byRoot.has(r)) byRoot.set(r, []); byRoot.get(r).push(t); }
  let yMin = 1e9, yMax = -1e9, zLo = 1e9, zHi = -1e9;
  for (let i = 0; i < vis.interior; i++) { yMin = Math.min(yMin, V[i * 3 + 1]); yMax = Math.max(yMax, V[i * 3 + 1]); zLo = Math.min(zLo, V[i * 3 + 2]); zHi = Math.max(zHi, V[i * 3 + 2]); }
  const mid = [0, (yMin + yMax) / 2, (zLo + zHi) / 2];
  const triPane = new Int16Array(nt).fill(-1), uv = new Float32Array(vis.nv * 2), panes = [];
  for (const tris of byRoot.values()) {
    if (tris.length < 2) continue;
    const verts = new Set(); let n = [0, 0, 0], c = [0, 0, 0], area = 0;
    const areas = [];
    for (const t of tris) {
      const a = T[t * 3] * 3, b = T[t * 3 + 1] * 3, d = T[t * 3 + 2] * 3;
      const e1 = [V[b] - V[a], V[b + 1] - V[a + 1], V[b + 2] - V[a + 2]], e2 = [V[d] - V[a], V[d + 1] - V[a + 1], V[d + 2] - V[a + 2]];
      const cr = cross(e1, e2), A = len(cr) / 2;
      n = add(n, mul(cr, 0.5)); area += A; areas.push(A);
      c = add(c, mul([(V[a] + V[b] + V[d]) / 3, (V[a + 1] + V[b + 1] + V[d + 1]) / 3, (V[a + 2] + V[b + 2] + V[d + 2]) / 3], A));
      for (let k = 0; k < 3; k++) verts.add(T[t * 3 + k]);
    }
    c = mul(c, 1 / Math.max(area, 1e-6)); n = norm(n);
    if (dot(n, sub(c, mid)) < 0) n = mul(n, -1);                         // pointing out of the car
    let u = Math.abs(n[1]) < 0.85 ? norm(cross([0, 1, 0], n)) : norm(cross(n, [0, 0, 1]));
    const v = norm(cross(n, u));
    const pts = [];
    for (const i of verts) {
      const d = [V[i * 3] - c[0], V[i * 3 + 1] - c[1], V[i * 3 + 2] - c[2]];
      uv[i * 2] = dot(d, u); uv[i * 2 + 1] = dot(d, v); pts.push([uv[i * 2], uv[i * 2 + 1]]);
    }
    // the outline: the convex hull of the pane in its own plane, at most 12 corners
    pts.sort((p, q) => p[0] - q[0] || p[1] - q[1]);
    const crs = (o, a, b) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]);
    const lo = [], hi = [];
    for (const p of pts) { while (lo.length >= 2 && crs(lo[lo.length - 2], lo[lo.length - 1], p) <= 0) lo.pop(); lo.push(p); }
    for (let k = pts.length - 1; k >= 0; k--) { const p = pts[k]; while (hi.length >= 2 && crs(hi[hi.length - 2], hi[hi.length - 1], p) <= 0) hi.pop(); hi.push(p); }
    let hull = lo.slice(0, -1).concat(hi.slice(0, -1));
    if (hull.length > 12) { const keep = []; for (let k = 0; k < 12; k++) keep.push(hull[Math.floor(k * hull.length / 12)]); hull = keep; }
    let uMin = 1e9, uMax = -1e9, vMin = 1e9, vMax = -1e9;
    for (const p of hull) { uMin = Math.min(uMin, p[0]); uMax = Math.max(uMax, p[0]); vMin = Math.min(vMin, p[1]); vMax = Math.max(vMax, p[1]); }
    // the windscreen (facing forward, ahead of the middle of the car) is laminated; every other window tempered
    const laminated = n[2] > 0.4 && c[2] > mid[2];
    const index = panes.length;
    for (const t of tris) triPane[t] = index;
    panes.push({ tris, verts: Int32Array.from(verts), areas, area, c, n, u, v, hull, laminated, size: Math.max(uMax - uMin, vMax - vMin), box: [uMin, uMax, vMin, vMax] });
  }
  vis.triPane = triPane; vis.glassUV = uv;
  return (vis.panes = panes);
}
// this car's own breakage of those panes
function paneState(b) {
  const panes = buildPanes(b.vis);
  if (!b.glassPanes || b.glassPanes.length !== panes.length) b.glassPanes = panes.map(() => ({ st: 0, imp: [], slot: -1, peak: 0, fallAt: 0, hang: false, seed: Math.random() * 97, last: 0, stress: 0 }));
  return b.glassPanes;
}
function paneWrite(b, k) {
  const ps = b.glassPanes[k], pane = b.vis.panes[k];
  if (ps.slot < 0) { if (!PANES.free.length) return; ps.slot = PANES.free.pop(); }
  const d = PANES.data, o = ps.slot * PANES.W * 4;
  d.fill(0, o, o + PANES.W * 4);
  d[o] = ps.st; d[o + 1] = ps.imp.length; d[o + 2] = pane.hull.length; d[o + 3] = ps.seed;
  pane.hull.forEach((p, i) => { d[o + 4 + i * 2] = p[0]; d[o + 5 + i * 2] = p[1]; });
  ps.imp.forEach((m, i) => { const q = o + (7 + i * 2) * 4; d.set([m.u, m.v, m.sev, m.seed, m.kind, m.dir, m.reach || 0, 0], q); });
  PANES.dirty = true;
}
// every pane back to new (the car was repaired, or came back as a new car)
function panesReset(b) {
  if (!b.glassPanes) return;
  for (const ps of b.glassPanes) { if (ps.slot >= 0) { PANES.data.fill(0, ps.slot * PANES.W * 4, (ps.slot + 1) * PANES.W * 4); PANES.free.push(ps.slot); } }
  PANES.dirty = true; b.glassPanes = null; b.crumbs = null;
}
function panesRelease(bodies) { for (const b of bodies || []) if (b.glassPanes) panesReset(b); }
// How hard each pane has been hit: the permanent bending of the structure round it (plastic strain at its frame) and the
// stretch of the glass itself. Where it is worst is where the crack starts.
function glassDamage(b, vis, sp, nodeDamage) {
  const panes = buildPanes(vis), state = paneState(b), T = vis.t, now = performance.now();
  const cf0 = carFrame(b), mid0 = lerp3(cf0.pr, cf0.pf, 0.5), dist = len(sub(mid0, camPos)), tnow = now / 1000;
  if (b.glassMid && tnow > b.glassT + 1e-3) b.glassVel = mul(sub(mid0, b.glassMid), 1 / (tnow - b.glassT));
  b.glassMid = mid0; b.glassT = tnow;
  let reset = false;
  for (let k = 0; k < panes.length; k++) {
    const pane = panes[k], ps = state[k];
    let worst = 0, at = pane.verts[0];
    for (const i of pane.verts) { const d = nodeDamage(i); if (d > worst) { worst = d; at = i; } }
    let strain = 0, sAt = at;
    for (const t of pane.tris) {
      const ia = T[t * 3] * 3, ib = T[t * 3 + 1] * 3, ic = T[t * 3 + 2] * 3;
      const e = Math.max(Math.abs(hyp3(sp[ia] - sp[ib], sp[ia + 1] - sp[ib + 1], sp[ia + 2] - sp[ib + 2]) / vis.rest[t * 3] - 1),
        Math.abs(hyp3(sp[ib] - sp[ic], sp[ib + 1] - sp[ic + 1], sp[ib + 2] - sp[ic + 2]) / vis.rest[t * 3 + 1] - 1),
        Math.abs(hyp3(sp[ic] - sp[ia], sp[ic + 1] - sp[ia + 1], sp[ic + 2] - sp[ia + 2]) / vis.rest[t * 3 + 2] - 1));
      if (e > strain) { strain = e; sAt = T[t * 3]; }
    }
    const sLevel = Math.max(0, (strain - 0.03) * 1.2), level = Math.max(worst, sLevel), point = sLevel > worst ? sAt : at;
    // plastic strain never goes back down by itself: when it does, the car has been repaired or replaced
    if (ps.st && ps.peak > 0.02 && level < ps.peak * 0.15) { reset = true; break; }
    ps.peak = Math.max(ps.peak, level);
    const pu = vis.glassUV[point * 2], pv = vis.glassUV[point * 2 + 1];
    if (pane.laminated) {
      // a spider web where it was hit; more of them, and bigger, as the damage grows
      const sev = clamp((level - 0.008) / 0.1, 0.22, 1);
      if (level > 0.02 && (!ps.imp.length || level > ps.last + 0.025)) {
        let near = null;
        for (const m of ps.imp) if (m.kind === 0 && Math.hypot(m.u - pu, m.v - pv) < 0.22) near = m;
        if (near) near.sev = Math.max(near.sev, sev);
        else if (ps.imp.length < 8) ps.imp.push({ u: pu, v: pv, sev, seed: Math.random() * 100, kind: 0, dir: 0 });
        ps.st = 1; ps.last = level; paneWrite(b, k); sound.glassCrack(dist, sev);
      }
      // the frame bent out of shape: long cracks run in from the edge of the screen, forking as they go
      if (level > 0.055 + ps.stress * 0.05 && ps.stress < 3 && ps.imp.length < 8) {
        let best = pane.hull[0], bd = 1e9;
        for (const p of pane.hull) { const d = Math.hypot(p[0] - pu, p[1] - pv); if (d < bd) { bd = d; best = p; } }
        const dir = Math.atan2(-best[1], -best[0]) + (Math.random() - 0.5) * 0.9;
        ps.imp.push({ u: best[0] * 0.97, v: best[1] * 0.97, sev: clamp(level * 6, 0.4, 1), seed: Math.random() * 100, kind: 1, dir, reach: pane.size * (0.45 + 0.4 * Math.random()) });
        ps.stress++; ps.st = 1; paneWrite(b, k); sound.glassCrack(dist, 0.5);
      }
    } else if (ps.st === 0 && level > 0.045) {
      // tempered: the whole pane goes at once
      ps.st = 2; ps.imp.push({ u: pu, v: pv, sev: 1, seed: Math.random() * 100, kind: 2, dir: 0 });
      ps.hang = Math.random() < 0.18;                       // now and then it stays in the frame, crazed, until the next knock
      ps.fallAt = now + 70 + Math.random() * 380; ps.last = level;
      paneWrite(b, k); sound.glassShatter(dist, pane.area);
    } else if (ps.st === 2 && ((!ps.hang && now > ps.fallAt) || (ps.hang && level > ps.last + 0.04))) {
      ps.st = 3; paneWrite(b, k); glassFalls(b, vis, sp, pane, ps);
    }
  }
  if (reset) panesReset(b);
}
// ---- the pieces: small cubes of tempered glass falling, bouncing and lying where they land - on the road, or on the
// seats and the floor of the car (those stay with the car)
const CHIPS = { p: [], max: 2600 };
function glassFalls(b, vis, sp, pane, ps) {
  const T = vis.t, cf = carFrame(b), mid = lerp3(cf.pr, cf.pf, 0.5);
  const vel = b.glassVel || [0, 0, 0];
  const count = clamp(Math.round(pane.area * 1100), 40, 420);
  // which way it was pushed: in from the side that was hit (into the cabin) most of the time
  const out = norm(add(add(mul(cf.right, pane.n[0]), mul(cf.up, pane.n[1])), mul(cf.f, pane.n[2])));
  const inward = Math.random() < 0.7 ? -1 : 1;
  for (let k = 0; k < count; k++) {
    let r = Math.random() * pane.area, j = 0;
    while (j < pane.tris.length - 1 && r > pane.areas[j]) { r -= pane.areas[j]; j++; }
    const t = pane.tris[j], a = T[t * 3] * 3, bb = T[t * 3 + 1] * 3, c = T[t * 3 + 2] * 3;
    let x = Math.random(), y = Math.random(); if (x + y > 1) { x = 1 - x; y = 1 - y; }
    const p = [sp[a] + (sp[bb] - sp[a]) * x + (sp[c] - sp[a]) * y, sp[a + 1] + (sp[bb + 1] - sp[a + 1]) * x + (sp[c + 1] - sp[a + 1]) * y, sp[a + 2] + (sp[bb + 2] - sp[a + 2]) * x + (sp[c + 2] - sp[a + 2]) * y];
    const push = (0.4 + Math.random() * 1.6) * inward;
    const v = add(add(vel, mul(out, push)), [(Math.random() - 0.5) * 0.8, Math.random() * 0.6, (Math.random() - 0.5) * 0.8]);
    if (CHIPS.p.length >= CHIPS.max) CHIPS.p.splice(0, 64);
    CHIPS.p.push({ p, v, s: 0.004 + Math.random() * 0.007, n: norm([Math.random() - 0.5, Math.random() - 0.5, Math.random() - 0.5]), age: 0, life: 50 + Math.random() * 40, rest: false, car: b, local: null });
  }
}
function drawChips(dt) {
  if (!CHIPS.p.length) return;
  const camF = norm(sub(camTarget, camPos));
  const groundAt = (x, z) => MapView.active ? MapView.heightAt(x, z) : 0;
  const frames = new Map();
  for (let i = CHIPS.p.length - 1; i >= 0; i--) {
    const c = CHIPS.p[i];
    c.age += dt;
    if (c.age > c.life || (c.car && !scene.cars.includes(c.car))) { CHIPS.p.splice(i, 1); continue; }
    let p;
    if (c.local) {
      // lying in the car: carried with it
      let f = frames.get(c.car); if (!f) { f = carFrame(c.car); frames.set(c.car, f); }
      p = add(f.pr, add(add(mul(f.right, c.local[0]), mul(f.up, c.local[1])), mul(f.f, c.local[2])));
    } else {
      if (!c.rest) {
        c.v[1] -= 9.81 * dt;
        c.p = add(c.p, mul(c.v, dt));
        // inside the cabin, below the seat tops: it lands on the seats or the floor and stays with the car
        if (c.car && c.age > 0.05) {
          let f = frames.get(c.car); if (!f) { f = carFrame(c.car); frames.set(c.car, f); }
          const d = sub(c.p, f.pr), lx = dot(d, f.right), ly = dot(d, f.up), lz = dot(d, f.f), hw = 0.72, seatTop = 0.32;
          if (Math.abs(lx) < hw && lz > -0.6 && lz < f.L + 0.15 && ly < seatTop && ly > -0.2) {
            c.local = [lx, Math.max(0.02, Math.min(ly, Math.abs(lx) > 0.12 && Math.abs(lx) < 0.6 ? 0.27 : 0.04)) + Math.random() * 0.01, lz];
            c.life = Math.max(c.life, 600);
            continue;
          }
        }
        const g = groundAt(c.p[0], c.p[2]) + 0.003;
        if (c.p[1] < g) {
          c.p[1] = g;
          if (Math.abs(c.v[1]) > 0.6) { c.v = [c.v[0] * 0.5, -c.v[1] * 0.3, c.v[2] * 0.5]; c.n = norm([Math.random() - 0.5, 1, Math.random() - 0.5]); }
          else { c.rest = true; c.n = norm([(Math.random() - 0.5) * 0.4, 1, (Math.random() - 0.5) * 0.4]); }
        }
      }
      p = c.p;
    }
    const to = sub(p, camPos), d2 = dot(to, to);
    if (d2 > 400 || dot(to, camF) < 0) continue;
    // a tiny cube corner catching the light: bright when its face mirrors the sun (or the street lights) at you
    const n = c.local || c.rest ? c.n : norm(add(c.n, [Math.sin(c.age * 23 + i), Math.cos(c.age * 19 + i), Math.sin(c.age * 17)]));
    const view = norm(mul(to, -1)), refl = sub(mul(n, 2 * dot(n, view)), view);
    const glint = Math.pow(Math.max(0, dot(refl, SUN)), 60) * (MapView.night ? 0.3 : 1);
    const base = MapView.night ? 0.12 : 0.42, k = Math.min(1, base + glint * 2.5);
    const col = [k * 0.86, k * 0.95, k * 0.93, 1];
    const r = norm(cross(n, Math.abs(n[1]) < 0.9 ? [0, 1, 0] : [1, 0, 0])), u = cross(n, r), s = c.s;
    B.unlit.tri(add(p, mul(r, s)), add(p, add(mul(r, -s * 0.5), mul(u, s * 0.87))), add(p, add(mul(r, -s * 0.5), mul(u, -s * 0.87))), col);
  }
}

// ---------------------------------------------------------------- lamps of every car, the police beacons
// What the server says each car's lamps are doing (CarLights bits): 1 brake, 2 left, 4 right, 8 hazard, 16 beacons, 32 siren, 64 yelp.
const carLights = b => b.lightOff !== undefined && frame ? frame[b.lightOff] | 0 : 0;
// A light bar's pattern: three quick flashes on the red side, then three on the blue; close to the chase (yelp) faster and
// both sides together in turn. Returns [red on, blue on].
function beaconState(b, lights, now) {
  if (!(lights & 16)) return [false, false];
  const t = (now + (b.blinkPhase || 0) * 1.7) % 1200, fast = (lights & 64) !== 0;
  if (fast) { const q = (now + (b.blinkPhase || 0)) % 500; return [q < 250 && (q % 125) < 70, q >= 250 && (q % 125) < 70]; }
  const half = t < 600, k = (t % 600) % 150;
  return [half && k < 80, !half && k < 80];
}
// the key a cached skin is drawn with: a change of any lamp redraws it
function lampKey(b) {
  const l = carLights(b);
  if (!l) return 0;
  const now = performance.now(), flash = ((now + (b.blinkPhase || 0)) % 667) < 333, bc = beaconState(b, l, now);
  return (l & 1) | ((l & 14) && flash ? l & 14 : 0) | (bc[0] ? 64 : 0) | (bc[1] ? 128 : 0);
}
// the light bar's glow, and the beacons as lights for the night (they light up the street, the cars and the cabin red and blue)
const BEACONS = [];
function beaconGlow(b, LG, sp, on) {
  for (let j = 0; j < LG.groups.length; j++) {
    const g = LG.groups[j];
    if ((g.m !== 34 && g.m !== 35) || !b.lamps[j].ok) continue;
    let cx = 0, cy = 0, cz = 0;
    for (const v of g.verts) { cx += sp[v * 3]; cy += sp[v * 3 + 1]; cz += sp[v * 3 + 2]; }
    const n = g.verts.length || 1, p = [cx / n, cy / n + 0.03, cz / n], red = g.m === 34, lit = red ? on[0] : on[1];
    const col = red ? [1, 0.1, 0.06] : [0.15, 0.35, 1];
    if (lit) halo(p, col, MapView.night ? 1.6 : 0.75);
    BEACONS.push({ p, col, on: lit, car: b });
  }
}

function drawVisual(b, hideHood, wantShadow, shadowCol, drop, lod) {
  const vis = b.vis, tr = b.tris, tc = vis.tc, sp = vis.sp, sn = vis.sn, f = frame, off = b.off;
  for (let t = 0, nt = tr.length / 3; t < nt; t++) {
    const a = off + tr[t * 3] * 3, c1 = off + tr[t * 3 + 1] * 3, c2 = off + tr[t * 3 + 2] * 3, o = t * 12;
    const ax = f[a], ay = f[a + 1], az = f[a + 2], ux = f[c1] - ax, uy = f[c1 + 1] - ay, uz = f[c1 + 2] - az, vx = f[c2] - ax, vy = f[c2 + 1] - ay, vz = f[c2 + 2] - az;
    let nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx; const l = hyp3(nx, ny, nz) || 1;
    tc[o] = ax; tc[o + 1] = ay; tc[o + 2] = az; tc[o + 3] = ux; tc[o + 4] = uy; tc[o + 5] = uz; tc[o + 6] = vx; tc[o + 7] = vy; tc[o + 8] = vz; tc[o + 9] = nx / l; tc[o + 10] = ny / l; tc[o + 11] = nz / l;
  }
  const bt = vis.bt, bd = vis.bd;
  // further away only the outside of the body is needed: the interior and the fine detail are not skinned or drawn
  const nvDraw = lod ? vis.detail : vis.nv, lodc = vis.lodc;
  for (let i = 0; i < nvDraw; i++) {
    let x = 0, y = 0, z = 0;
    for (let k = 0; k < 3; k++) {
      const o = bt[i * 3 + k] * 12, d = i * 12 + k * 4, b1 = bd[d], b2 = bd[d + 1], h = bd[d + 2], w = bd[d + 3];
      x += w * (tc[o] + b1 * tc[o + 3] + b2 * tc[o + 6] + h * tc[o + 9]);
      y += w * (tc[o + 1] + b1 * tc[o + 4] + b2 * tc[o + 7] + h * tc[o + 10]);
      z += w * (tc[o + 2] + b1 * tc[o + 5] + b2 * tc[o + 8] + h * tc[o + 11]);
    }
    sp[i * 3] = x; sp[i * 3 + 1] = y; sp[i * 3 + 2] = z;
  }
  if (!lod) smoothDents(b, vis, sp);
  // smooth normals from the deformed surface, so dents catch the light
  sn.fill(0);
  const T = vis.t;
  for (let t = 0; t < vis.nt; t++) {
    if (lod ? T[t * 3] >= vis.interior || (lodc && lodc[t] === 1) : lodc && lodc[t] === 2) continue;
    const a = T[t * 3] * 3, c1 = T[t * 3 + 1] * 3, c2 = T[t * 3 + 2] * 3;
    const ux = sp[c1] - sp[a], uy = sp[c1 + 1] - sp[a + 1], uz = sp[c1 + 2] - sp[a + 2], vx = sp[c2] - sp[a], vy = sp[c2 + 1] - sp[a + 1], vz = sp[c2 + 2] - sp[a + 2];
    const nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
    sn[a] += nx; sn[a + 1] += ny; sn[a + 2] += nz; sn[c1] += nx; sn[c1 + 1] += ny; sn[c1 + 2] += nz; sn[c2] += nx; sn[c2 + 1] += ny; sn[c2 + 2] += nz;
  }
  let deformed = 0;
  const zones = [0, 0, 0, 0];
  vis.ready = true;
  const dOff = b.dmgOff;
  // permanent deformation at a body vertex = the worst of the three physics nodes it mainly hangs on
  const nodeDamage = i => { const p = bt[i * 3] * 3; return Math.max(f[dOff + tr[p]], f[dOff + tr[p + 1]], f[dOff + tr[p + 2]]); };
  glassDamage(b, vis, sp, nodeDamage);
  const lights = carLights(b), nowMs = performance.now();
  const braking = (b.player && !onFoot && (keys.KeyS || keys.ArrowDown)) || (lights & 1) !== 0;
  const flash = ((nowMs + (b.blinkPhase || 0)) % 667) < 333;
  const indL = b.player ? blinkOn && indicator === 1 : (lights & 10) !== 0 && flash, indR = b.player ? blinkOn && indicator === 2 : (lights & 12) !== 0 && flash;
  const hazardP = b.player && (lights & 8) !== 0 && flash;
  const beacon = beaconState(b, lights, nowMs);
  const livL = b.livLayer >= 0 && vis.liv ? b.livLayer : -1, livUV = livL >= 0 ? vis.liv.uv : null, livHas = livL >= 0 ? vis.liv.has : null;
  // lamps glow; the headlights and running lights by how far they have been switched on (the garage fades them up)
  const lv = b.player ? lampLevel : 1, mixL = (off, on) => [off[0] + (on[0] - off[0]) * lv, off[1] + (on[1] - off[1]) * lv, off[2] + (on[2] - off[2]) * lv, 1];
  const headCol = mixL([0.16, 0.16, 0.15], [1, 0.97, 0.88]), drlCol = mixL([0.12, 0.13, 0.14], [0.92, 0.97, 1.0]);
  const lampCol = m => m === 4 ? headCol : m === 28 ? drlCol : m === 5 ? (braking ? [1, 0.14, 0.1, 1] : [0.55 * (0.35 + 0.65 * lv), 0.04, 0.04, 1])
    : m === 34 ? (beacon[0] ? [1, 0.07, 0.05, 1] : [0.2, 0.02, 0.02, 1]) : m === 35 ? (beacon[1] ? [0.12, 0.3, 1, 1] : [0.02, 0.04, 0.2, 1])
    : (((indL || hazardP) && (m === 6 || m === 8)) || ((indR || hazardP) && (m === 7 || m === 9))) ? [1, 0.66, 0.06, 1] : [0.62, 0.36, 0.08, 1];
  const skinEnd = vis.extra;
  const LG = lampState(b, vis, sp);
  // the hood lifting off for the engine view: up and slightly forward, eased
  const hoodT = b.player && screen === 'garage' ? hoodLift : 0, hoodE = hoodT * hoodT * (3 - 2 * hoodT);
  let hoodOff = null;
  if (hoodE > 0.001 && hoodE < 0.999) { const cf = carFrame(b); hoodOff = add(mul(cf.up, hoodE * 0.55), mul(cf.f, hoodE * 0.25)); }
  for (let t = 0; t < vis.nt; t++) {
    if (lod ? T[t * 3] >= vis.interior || (lodc && lodc[t] === 1) : lodc && lodc[t] === 2) continue;
    const ia = T[t * 3] * 3, ib = T[t * 3 + 1] * 3, ic = T[t * 3 + 2] * 3, m = vis.m[t];
    const e0 = hyp3(sp[ia] - sp[ib], sp[ia + 1] - sp[ib + 1], sp[ia + 2] - sp[ib + 2]) / vis.rest[t * 3];
    const e1 = hyp3(sp[ib] - sp[ic], sp[ib + 1] - sp[ic + 1], sp[ib + 2] - sp[ic + 2]) / vis.rest[t * 3 + 1];
    const e2 = hyp3(sp[ic] - sp[ia], sp[ic + 1] - sp[ia + 1], sp[ic + 2] - sp[ia + 2]) / vis.rest[t * 3 + 2];
    const stretch = Math.max(e0, e1, e2), squash = Math.min(e0, e1, e2);
    // the strip where a door meets the body is a shut line, not a dent: it moves whenever the door does
    const seam = vis.rg && (vis.rg[ia / 3] !== vis.rg[ib / 3] || vis.rg[ib / 3] !== vis.rg[ic / 3]);
    if (!seam && T[t * 3] < skinEnd && (stretch > 1.05 || squash < 0.95)) {
      deformed++;
      // where on the undamaged car this panel sits: front / rear third, left / right half
      const rx = vis.v[ia] + vis.v[ib] + vis.v[ic], rz = (vis.v[ia + 2] + vis.v[ib + 2] + vis.v[ic + 2]) / 3;
      if (rz > vis.zHi - vis.zLen / 3) zones[0]++; else if (rz < vis.zLo + vis.zLen / 3) zones[1]++;
      if (rx < -0.9) zones[2]++; else if (rx > 0.9) zones[3]++;
    }
    if (stretch > 2.6) continue;                       // sheet metal torn apart: a part has come off here
    // metal torn where the structure underneath has actually broken
    if (stretch > 1.8 && m !== 1 && T[t * 3] < vis.interior && nodeDamage(ia / 3) >= 0.25 && nodeDamage(ib / 3) >= 0.25 && nodeDamage(ic / 3) >= 0.25) continue;
    if (hideHood && m === 10 && hoodE >= 0.999) continue;
    let batch = B.solid, col = vis.col[t];
    const kind = vis.kind[t];
    if (m === 1 && vis.net && vis.net.has[t]) continue;        // the driver's window: an open frame with a safety net in it
    if (m === 1) {
      // Glass: a pane that has cracked is drawn with its own coordinates and its slot in the pane table, and the shader
      // draws the cracks (see glassDamage); an intact one is plain tinted glass.
      batch = B.carGlass;
      const pk = vis.triPane ? vis.triPane[t] : -1, ps = pk >= 0 && b.glassPanes ? b.glassPanes[pk] : null;
      if (ps && ps.st && ps.slot >= 0) {
        batch.mt = vis.mt[t];
        const L = -(1000 + ps.slot), U = vis.glassUV;
        batch.v3t(sp[ia], sp[ia + 1], sp[ia + 2], sn[ia], sn[ia + 1], sn[ia + 2], col, U[ia / 3 * 2], U[ia / 3 * 2 + 1], L);
        batch.v3t(sp[ib], sp[ib + 1], sp[ib + 2], sn[ib], sn[ib + 1], sn[ib + 2], col, U[ib / 3 * 2], U[ib / 3 * 2 + 1], L);
        batch.v3t(sp[ic], sp[ic + 1], sp[ic + 2], sn[ic], sn[ic + 1], sn[ic + 2], col, U[ic / 3 * 2], U[ic / 3 * 2 + 1], L);
        continue;
      }
    } else if (kind === 2) {
      const g = LG.tri[t];
      // a broken lamp: a dark, shattered lens in its housing, no light
      if (g >= 0 && !b.lamps[g].ok) { batch = B.carGlass; col = [0.2, 0.2, 0.22, 0.75]; }
      else { batch = B.unlit; col = m === 19 || m === 32 ? col : lampCol(m); }
    }
    else if (kind === 1) batch = B.carGlass;
    batch.mt = vis.mt[t];
    if (m === 10 && hoodOff) {
      // the hood on its way up: drawn whole, with its own flat normal, shifted along the lift
      const o = hoodOff, ux = sp[ib] - sp[ia], uy = sp[ib + 1] - sp[ia + 1], uz = sp[ib + 2] - sp[ia + 2], vx = sp[ic] - sp[ia], vy = sp[ic + 1] - sp[ia + 1], vz = sp[ic + 2] - sp[ia + 2];
      const fx = uy * vz - uz * vy, fy = uz * vx - ux * vz, fz = ux * vy - uy * vx;
      for (const i of [ia, ib, ic]) batch.v3(sp[i] + o[0], sp[i + 1] + o[1], sp[i + 2] + o[2], fx, fy, fz, col);
      continue;
    }
    if (livHas && livHas[t]) {
      // a painted panel carrying part of the livery: the decals are glued to these vertices and deform with them
      const o6 = t * 6;
      let ax = sn[ia], ay = sn[ia + 1], az = sn[ia + 2], bx = sn[ib], by = sn[ib + 1], bz = sn[ib + 2], cx = sn[ic], cy = sn[ic + 1], cz = sn[ic + 2];
      if (stretch > 1.12 || squash < 0.88) {
        const ux = sp[ib] - sp[ia], uy = sp[ib + 1] - sp[ia + 1], uz = sp[ib + 2] - sp[ia + 2], vx = sp[ic] - sp[ia], vy = sp[ic + 1] - sp[ia + 1], vz = sp[ic + 2] - sp[ia + 2];
        ax = bx = cx = uy * vz - uz * vy; ay = by = cy = uz * vx - ux * vz; az = bz = cz = ux * vy - uy * vx;
      }
      batch.v3t(sp[ia], sp[ia + 1], sp[ia + 2], ax, ay, az, col, livUV[o6], livUV[o6 + 1], livL);
      batch.v3t(sp[ib], sp[ib + 1], sp[ib + 2], bx, by, bz, col, livUV[o6 + 2], livUV[o6 + 3], livL);
      batch.v3t(sp[ic], sp[ic + 1], sp[ic + 2], cx, cy, cz, col, livUV[o6 + 4], livUV[o6 + 5], livL);
    } else if (stretch > 1.12 || squash < 0.88) {
      // a crease: draw the panel with its own flat normal, so the fold shows as a sharp edge
      const ux = sp[ib] - sp[ia], uy = sp[ib + 1] - sp[ia + 1], uz = sp[ib + 2] - sp[ia + 2], vx = sp[ic] - sp[ia], vy = sp[ic + 1] - sp[ia + 1], vz = sp[ic + 2] - sp[ia + 2];
      const fx = uy * vz - uz * vy, fy = uz * vx - ux * vz, fz = ux * vy - uy * vx;
      batch.v3(sp[ia], sp[ia + 1], sp[ia + 2], fx, fy, fz, col); batch.v3(sp[ib], sp[ib + 1], sp[ib + 2], fx, fy, fz, col); batch.v3(sp[ic], sp[ic + 1], sp[ic + 2], fx, fy, fz, col);
    } else {
      batch.v3(sp[ia], sp[ia + 1], sp[ia + 2], sn[ia], sn[ia + 1], sn[ia + 2], col);
      batch.v3(sp[ib], sp[ib + 1], sp[ib + 2], sn[ib], sn[ib + 1], sn[ib + 2], col);
      batch.v3(sp[ic], sp[ic + 1], sp[ic + 2], sn[ic], sn[ic + 1], sn[ic + 2], col);
    }
    if (wantShadow && m !== 1 && kind !== 1 && T[t * 3] < vis.extra) {
      for (const i of [ia, ib, ic]) { const q = shadowPoint(sp[i], sp[i + 1], sp[i + 2]); B.shadow.v3(q[0], q[1], q[2], SH.nx, SH.ny, SH.nz, shadowCol); }
    }
  }
  B.solid.mt = MT.plastic;
  if (lights & 16) beaconGlow(b, LG, sp, beacon);
  vis.deformed = deformed; vis.zones = zones;
  if (vis.net && !lod) drawWindowNet(vis, sp);
  const seamCol = [0.012, 0.012, 0.015, 1];
  if (lod) {
    for (let i = 0; i < vis.seams.length; i += 2) {
      const a = vis.seams[i] * 3, c = vis.seams[i + 1] * 3;
      B.lines.v3(sp[a], sp[a + 1], sp[a + 2], 0, 1, 0, seamCol); B.lines.v3(sp[c], sp[c + 1], sp[c + 2], 0, 1, 0, seamCol);
    }
    return;
  }
  // panel gaps up close: a narrow dark channel lying in the surface, a few millimetres wide, following every dent
  B.solid.mt = MT.cavity;
  for (let i = 0; i < vis.seams.length; i += 2) {
    const ia = vis.seams[i] * 3, ic = vis.seams[i + 1] * 3;
    const nx = sn[ia] + sn[ic], ny = sn[ia + 1] + sn[ic + 1], nz = sn[ia + 2] + sn[ic + 2], nl = hyp3(nx, ny, nz) || 1;
    const dx = sp[ic] - sp[ia], dy = sp[ic + 1] - sp[ia + 1], dz = sp[ic + 2] - sp[ia + 2];
    if (dx * dx + dy * dy + dz * dz > 0.09) continue;                    // torn apart
    let sx = (ny * dz - nz * dy) / nl, sy = (nz * dx - nx * dz) / nl, sz = (nx * dy - ny * dx) / nl; const sl = hyp3(sx, sy, sz) || 1;
    const k = 0.0022 / sl, lift = 0.0009 / nl; sx *= k; sy *= k; sz *= k;
    const lx = nx * lift, ly = ny * lift, lz = nz * lift;
    B.solid.v3(sp[ia] + sx + lx, sp[ia + 1] + sy + ly, sp[ia + 2] + sz + lz, nx, ny, nz, seamCol); B.solid.v3(sp[ic] + sx + lx, sp[ic + 1] + sy + ly, sp[ic + 2] + sz + lz, nx, ny, nz, seamCol); B.solid.v3(sp[ic] - sx + lx, sp[ic + 1] - sy + ly, sp[ic + 2] - sz + lz, nx, ny, nz, seamCol);
    B.solid.v3(sp[ia] + sx + lx, sp[ia + 1] + sy + ly, sp[ia + 2] + sz + lz, nx, ny, nz, seamCol); B.solid.v3(sp[ic] - sx + lx, sp[ic + 1] - sy + ly, sp[ic + 2] - sz + lz, nx, ny, nz, seamCol); B.solid.v3(sp[ia] - sx + lx, sp[ia + 1] - sy + ly, sp[ia + 2] - sz + lz, nx, ny, nz, seamCol);
  }
  B.solid.mt = MT.plastic;
}

function crackNeighbours(b, t) {
  const mine = [b.tris[t * 3], b.tris[t * 3 + 1], b.tris[t * 3 + 2]];
  for (let o = 0; o < b.tris.length / 3; o++) {
    if (!b.triGlass[o] || b.glassState[o]) continue;
    let shared = 0;
    for (let e = 0; e < 3; e++) if (mine.includes(b.tris[o * 3 + e])) shared++;
    if (shared >= 2) b.glassState[o] = 1; // the crack runs into the pane next to it
  }
}

const anchor = (b, k) => { const i = b.vis.anchors[k] * 3, sp = b.vis.sp; return [sp[i], sp[i + 1], sp[i + 2]]; };

// Moving parts of the interior: the steering wheel turns with the front wheels, the needles show speed and revs.
function drawControls(b, cf) {
  if (!b.vis || !b.vis.ready) return;
  const hub = anchor(b, 1), col = [0.06, 0.06, 0.07, 1];
  const tilt = norm(add(mul(cf.up, 0.93), mul(cf.f, 0.36))), axis = norm(cross(cf.right, tilt));   // wheel plane leans towards the driver
  const steer = b.player && header ? header[16] * 7 : 0;
  let prev = null;
  // the rim turns clockwise (as the driver sees it) for a right turn - the same angle that turns the front wheels,
  // times the steering ratio - and its three spokes stand at three, six and nine o'clock when the wheels are straight
  const rimAt = t => add(mul(cf.right, Math.cos(t)), mul(tilt, Math.sin(t)));
  for (let i = 0; i <= 16; i++) {
    const t = i / 16 * Math.PI * 2 - steer, d = rimAt(t);
    const outer = add(hub, mul(d, 0.185)), inner = add(hub, mul(d, 0.155));
    if (prev) { B.solid.quad(prev[0], outer, inner, prev[1], col); B.solid.quad(prev[0], outer, add(outer, mul(axis, 0.025)), add(prev[0], mul(axis, 0.025)), col); }
    prev = [outer, inner];
  }
  for (const a of [0, Math.PI, Math.PI * 1.5]) {
    const d = rimAt(a - steer), inner = add(hub, mul(d, 0.155));
    B.solid.quad(add(hub, mul(axis, 0.01)), add(inner, mul(axis, 0.01)), add(inner, mul(d, -0.03)), add(hub, mul(cross(axis, d), 0.03)), col);
  }
  if (b.vis.anchors.length > 5) { drawGearLever(b, cf); drawHandbrake(b, cf); }
  if (!b.player || !header) return;
  const needle = (centre, frac) => {
    const a = (225 - 270 * clamp(frac, 0, 1)) * Math.PI / 180;
    const tip = add(centre, add(mul(cf.right, Math.cos(a) * 0.034), mul(cf.up, Math.sin(a) * 0.034)));
    B.lines.line(centre, tip, [0.9, 0.1, 0.05, 1]);
  };
  needle(anchor(b, 2), Math.abs(header[1]) / 200);
  needle(anchor(b, 3), header[2] / (b.redline * 1.1));
}

// ---------------------------------------------------------------- the gear lever and the handbrake
// Where the knob sits in the gate (columns across, rows fore and aft). An H pattern laid out for any number of gears:
// 1 forward-left, 2 back-left, 3 forward in the next column ...; reverse in the free slot of the last column (odd
// count) or forward of first in a column of its own (even count). The automatic has a straight P-R-N-D gate.
function gatePos(gear, n, manual, parked) {
  if (!manual) return [0, parked ? 1.5 : gear < 0 ? 0.75 : gear === 0 ? 0 : -0.75];
  const cols = Math.ceil(n / 2), c0 = -(cols - 1) / 2;
  if (gear === 0) return [0, 0];
  if (gear < 0) return n % 2 ? [c0 + (cols - 1), -1] : [c0 - 1, 1];
  return [c0 + ((gear - 1) >> 1), (gear - 1) % 2 ? -1 : 1];
}
// The lever's own motion: from wherever it is back to the neutral plane, across, and into the slot - one leg after
// the other, quick and positive with a small settle at the end, as a real lever moves through its gate.
const lever = { x: 0, z: 1, path: [], key: '', hb: 0 };
function leverStep(dt, target, manual) {
  const key = target.join(',');
  if (key !== lever.key) {
    lever.key = key;
    lever.path = manual && Math.abs(target[0] - lever.x) > 0.01 ? [[lever.x, 0], [target[0], 0], target] : [target];
  }
  let left = dt * 9;                              // gate units per second
  while (left > 0 && lever.path.length) {
    const p = lever.path[0], dx = p[0] - lever.x, dz = p[1] - lever.z, d = Math.hypot(dx, dz);
    if (d <= left) { lever.x = p[0]; lever.z = p[1]; lever.path.shift(); left -= d; }
    else { lever.x += dx / d * left; lever.z += dz / d * left; left = 0; }
  }
}
function drawGearLever(b, cf) {
  const P = anchor(b, 4), racing = !!b.racing, bench = b.car === 'pickup' || b.car === 'tow_truck';
  const g = b.player && header ? header[3] | 0 : 1, n = b.player && header ? (header[34] | 0) || 5 : 5;
  const manual = b.player && header ? (header[4] & 8192) !== 0 : !b.automatic, parked = b.player && header ? (header[4] & 128) !== 0 : false;
  if (b.player) leverStep(frameDt, gatePos(g, n, manual, parked), manual);
  const pos = b.player ? [lever.x, lever.z] : gatePos(1, n, manual, false);
  const L = bench ? 0.46 : racing ? 0.32 : 0.21, sx = bench ? 0.05 : 0.034, sz = bench ? 0.07 : 0.048;
  const knob = add(add(add(P, mul(cf.up, L)), mul(cf.right, pos[0] * sx)), mul(cf.f, pos[1] * sz));
  const dir = norm(sub(knob, P)), ref = Math.abs(dot(dir, cf.right)) < 0.9 ? cf.right : cf.f;
  B.solid.mt = racing || bench ? MT.chrome : MT.satin;
  cylinder(B.solid, lerp3(P, knob, 0.5), dir, norm(cross(dir, ref)), 0.0075, L * 0.5, 10, [0.75, 0.76, 0.78, 1], [0.75, 0.76, 0.78, 1], [0.75, 0.76, 0.78, 1]);
  if (!manual && !bench) {
    // an automatic: a gate plate with P R N D down a straight slot (the selected one lit), a grip with a thumb button
    const plate = add(P, mul(cf.up, 0.005));
    B.solid.mt = MT.plastic; obox(B.solid, add(plate, mul(cf.f, -0.0)), cf.right, cf.up, cf.f, [0.05, 0.004, 0.11], [0.04, 0.04, 0.045, 1]);
    const sel = !header ? 3 : parked ? 0 : (header[3] | 0) < 0 ? 1 : (header[3] | 0) === 0 ? 2 : 3;
    for (let k = 0; k < 4; k++) {
      const at = add(add(plate, mul(cf.f, 0.075 - k * 0.05)), add(mul(cf.right, 0.03), mul(cf.up, 0.005)));
      obox(B.solid, at, cf.right, cf.up, cf.f, [0.008, 0.002, 0.008], k === sel && b.player ? [1, 0.55, 0.15, 1] : [0.75, 0.75, 0.75, 1]);
    }
    B.solid.mt = MT.satin;
    obox(B.solid, add(knob, mul(dir, 0.03)), cf.right, dir, norm(cross(dir, cf.right)), [0.018, 0.045, 0.026], [0.08, 0.08, 0.085, 1]);
    obox(B.solid, add(knob, add(mul(dir, 0.055), mul(cf.right, 0.019))), cf.right, dir, norm(cross(dir, cf.right)), [0.004, 0.012, 0.009], [0.6, 0.6, 0.62, 1]);
    B.solid.mt = MT.plastic;
    return;
  }
  // the knob: a leather ball on a road car, a long T-handle on the old trucks, an aluminium cue ball in the race car
  B.solid.mt = racing ? MT.satin : bench ? MT.wood : MT.fabric;
  const kc = racing ? [0.72, 0.73, 0.75, 1] : bench ? [0.12, 0.1, 0.09, 1] : [0.05, 0.05, 0.055, 1];
  for (let k = 0; k < 4; k++) {
    const t0 = k / 4, r = 0.026 * Math.sin((0.2 + 0.8 * (k + 0.5) / 4) * Math.PI);
    cylinder(B.solid, add(knob, mul(dir, -0.01 + t0 * 0.045)), dir, norm(cross(dir, ref)), Math.max(0.012, r), 0.0058, 14, kc, kc, kc);
  }
  // the leather boot round the base, its folds following the lever
  if (!racing) {
    B.solid.mt = MT.fabric;
    const boot = [0.055, 0.042, 0.047, 0.032, 0.035, 0.02], up0 = cf.up;
    for (let k = 0; k + 1 < boot.length; k++) {
      const h0 = k * 0.016, h1 = (k + 1) * 0.016, a0 = add(P, mul(lerp3(up0, dir, k / boot.length), h0)), a1 = add(P, mul(lerp3(up0, dir, (k + 1) / boot.length), h1));
      const u1 = norm(cross(up0, cf.f)), v1 = cross(up0, u1);
      for (let i = 0; i < 14; i++) {
        const t0 = i / 14 * Math.PI * 2, t1 = (i + 1) / 14 * Math.PI * 2;
        const r = (a, t, rad) => add(a, add(mul(u1, Math.cos(t) * rad), mul(v1, Math.sin(t) * rad)));
        B.solid.quad(r(a0, t0, boot[k]), r(a0, t1, boot[k]), r(a1, t1, boot[k + 1]), r(a1, t0, boot[k + 1]), [0.035, 0.035, 0.04, 1]);
      }
    }
  }
  B.solid.mt = MT.plastic;
}
function drawHandbrake(b, cf) {
  if (b.racing) return;
  const H = anchor(b, 5), pull = b.player && header ? header[33] || 0 : 0;
  if (b.player) lever.hb += (pull - lever.hb) * Math.min(1, frameDt * 18);
  const hbv = b.player ? lever.hb : 0;
  if (b.car === 'pickup' || b.car === 'tow_truck') {
    // an old truck's parking brake: a T-handle that pulls straight out from under the dash
    const out = add(H, mul(cf.f, -(0.015 + hbv * 0.11)));
    B.solid.mt = MT.chrome;
    cylinder(B.solid, lerp3(H, out, 0.5), cf.f, cf.right, 0.006, Math.max(0.005, dot(sub(H, out), cf.f) * 0.5), 8, [0.7, 0.7, 0.72, 1], [0.7, 0.7, 0.72, 1], [0.7, 0.7, 0.72, 1]);
    B.solid.mt = MT.gloss;
    obox(B.solid, out, cf.right, cf.up, cf.f, [0.05, 0.012, 0.012], [0.05, 0.05, 0.055, 1]);
    B.solid.mt = MT.plastic;
    return;
  }
  // a lever between the seats: hinged at its front, rising towards the driver as it is pulled
  const a = 0.1 + hbv * 0.5, dir = norm(add(mul(cf.f, -Math.cos(a)), mul(cf.up, Math.sin(a)))), L = 0.27;
  const side = cf.right, upL = norm(cross(side, dir));
  B.solid.mt = MT.cabin;
  obox(B.solid, add(H, mul(dir, L * 0.4)), side, upL, dir, [0.016, 0.014, L * 0.4], [0.07, 0.07, 0.075, 1]);
  B.solid.mt = MT.fabric;
  obox(B.solid, add(H, mul(dir, L * 0.82)), side, upL, dir, [0.019, 0.019, L * 0.17], [0.04, 0.04, 0.045, 1]);
  B.solid.mt = MT.chrome;
  cylinder(B.solid, add(H, mul(dir, L + 0.004)), dir, side, 0.008, 0.006, 10, [0.8, 0.8, 0.82, 1], [0.8, 0.8, 0.82, 1], [0.8, 0.8, 0.82, 1]);
  B.solid.mt = MT.plastic;
}

function updateCamera(dt) {
  const b = scene && frame ? scene.player : null;
  let pos = camPos, target = camTarget, up = [0, 1, 0];
  if (b && onFoot && screen === 'hud' && camMode !== 2) {
    // on foot: behind and above the driver, or through their eyes; the mouse turns and looks up and down
    const head = walkerHead(), look = [Math.sin(walkYaw) * Math.cos(walkPitch), -Math.sin(walkPitch), Math.cos(walkYaw) * Math.cos(walkPitch)];
    if (footCam === 1) { pos = head; target = add(head, look); }
    else { target = add(head, [0, -0.05, 0]); pos = sub(target, mul(look, 3.2)); pos[1] += 0.3; }
    if (MapView.active) { const g = MapView.heightAt(pos[0], pos[2]), gw = MapView.heightAt(head[0], head[2]); if (head[1] > gw - 1 && pos[1] < g + 0.3) pos[1] = g + 0.3; }
    else if (pos[1] < 0.15) pos[1] = 0.15;
  } else if (b) {
    const cf = carFrame(b), mid = add(lerp3(cf.pr, cf.pf, 0.5), [0, 0.7, 0]);
    const showing = screen === 'menu' || screen === 'garage' || screen === 'livery';
    if (showing || camMode === 2) {
      // a goal set from outside (tests, the free camera helper) is taken as a jump
      if (orbit !== orbitSeen) { orbitGoal = { ...orbit }; orbitSeen = orbit; }
      // the menu turns slowly round the car once left alone; a flick of the mouse carries on a little after letting go
      idleSpin = screen === 'menu' && !drag ? Math.min(1, idleSpin + dt * 0.5) : 0;
      orbitGoal.yaw += dt * 0.1 * idleSpin * idleSpin;
      if (!drag && Math.abs(orbitVel) > 1e-4) { orbitGoal.yaw += orbitVel * dt; orbitVel *= Math.exp(-dt * 3.2); }
      const k = 1 - Math.exp(-dt * (drag ? 14 : 3.4));
      orbit.yaw += (orbitGoal.yaw - orbit.yaw) * k; orbit.pitch += (orbitGoal.pitch - orbit.pitch) * k; orbit.dist += (orbitGoal.dist - orbit.dist) * k;
      const cp = Math.cos(orbit.pitch), d = orbit.dist;
      if (screen === 'garage' && garageView === 'cabin') {
        pos = b.vis && b.vis.ready ? anchor(b, 0) : mid;
        const look = add(add(mul(cf.f, Math.cos(orbit.yaw) * cp), mul(cf.right, Math.sin(orbit.yaw) * cp)), mul(cf.up, -Math.sin(orbit.pitch) + 0.15));
        target = add(pos, look);
      } else {
        // in the garage the info card covers the lower part of the screen, so frame the car above it
        let want = screen === 'garage' ? add(mid, [0, -d * 0.17, 0]) : mid;
        if (showing) { focus = focus ? lerp3(focus, want, 1 - Math.exp(-dt * 5)) : want; want = focus; }
        target = want;
        pos = add(target, [Math.sin(orbit.yaw) * cp * d, Math.sin(orbit.pitch) * d, -Math.cos(orbit.yaw) * cp * d]);
        if ((screen === 'livery' || screen === 'menu') && innerWidth > 760) {
          // a panel covers one side: pan the view so the car sits in the free space beside it
          const side = norm(cross([0, 1, 0], sub(target, pos))), shift = mul(side, d * (screen === 'livery' ? 0.24 : -0.2));
          target = add(target, shift); pos = add(pos, shift);
        }
      }
      if (indoor()) {
        // stay inside the workshop
        const R = Garage.ROOM;
        pos = [clamp(pos[0], R.x0 + 0.5, R.x1 - 0.5), clamp(pos[1], 0.25, R.h - 0.6), clamp(pos[2], R.z0 + 0.5, R.z1 - 0.5)];
      }
    } else if (camMode === 0) {
      const flat = norm([cf.f[0], 0, cf.f[2]]);
      chaseDir = norm(lerp3(chaseDir, flat, 1 - Math.exp(-4 * dt)));
      target = add(mid, [0, 0.4, 0]); pos = add(sub(target, mul(chaseDir, S.dist)), [0, S.dist * 0.3, 0]);
    } else if (passenger && b.vis && b.vis.ready && b.vis.anchors.length > 7) {
      // from the rear bench: past the front seats and between them, out through the windscreen
      pos = anchor(b, rideRight ? 7 : 6);
      target = add(pos, add(add(mul(cf.f, 10), mul(cf.up, -1.2)), mul(cf.right, rideRight ? -1.2 : 1.2))); up = cf.up;
    } else {
      pos = b.vis && b.vis.ready ? anchor(b, 0) : mid;
      target = add(pos, add(mul(cf.f, 10), mul(cf.up, -1.6))); up = cf.up;
    }
    if (MapView.active) {
      // keep the camera above the land, except inside a tunnel (the car is then far below the hill surface)
      const carY = mid[1], g = MapView.heightAt(pos[0], pos[2]), gCar = MapView.heightAt(mid[0], mid[2]);
      if (carY > gCar - 2.5 && pos[1] < g + 0.6) pos[1] = g + 0.6;
    } else if (pos[1] < 0.15) pos[1] = 0.15;
  }
  if (camBlend < 1 && camFrom) {            // smooth switch between camera modes
    camBlend = Math.min(1, camBlend + dt / camBlendDur);
    const t = camBlend < 0.5 ? 4 * camBlend * camBlend * camBlend : 1 - Math.pow(-2 * camBlend + 2, 3) / 2;   // ease in and out
    pos = lerp3(camFrom.pos, pos, t); target = lerp3(camFrom.target, target, t); up = norm(lerp3(camFrom.up, up, t));
  }
  // a fixed viewpoint for the automated checks: window.__look = [eye, target]
  if (window.__look) { pos = window.__look[0]; target = window.__look[1]; up = [0, 1, 0]; }
  camPos = pos; camTarget = target; camUp = up;
}

// ---------------------------------------------------------------- presentation: scene changes, hood, lamps, floor shadow
// A scene change (another car, back from a drive) hides behind a short fade: the new car arrives and settles on its
// wheels unseen, then the picture fades back in while the camera glides the last metre and the lamps come on.
const veil = { el: $('veil'), waiting: true, arrived: 0, after: null };
function presentScene(startFn, delay) {
  veil.waiting = true; veil.arrived = 0; veil.el.classList.add('on');
  if (delay) setTimeout(startFn, delay); else startFn();
}
let hoodLift = 0, lampStart = 0;
function presentation(dt, now) {
  if (veil.waiting && veil.arrived && frame && now - veil.arrived > 320) {
    veil.waiting = false; veil.el.classList.remove('on');
    if (indoor()) {
      // arrive: start a little further out and to one side, ease in; the lights come on a moment later
      orbit = { yaw: orbitGoal.yaw - 0.3, pitch: orbitGoal.pitch + 0.05, dist: orbitGoal.dist + 1.3 }; orbitSeen = orbit; focus = null;
      lampStart = now + 380; lampLevel = 0;
    }
    if (veil.after) { const f = veil.after; veil.after = null; f(); }
  }
  if (!indoor() || screen === 'hud') lampLevel = 1;
  else if (lampStart) { const t = clamp((now - lampStart) / 900, 0, 1); lampLevel = t * t * (3 - 2 * t); }
  const want = screen === 'garage' && garageView === 'hood' ? 1 : 0;
  hoodLift = want > hoodLift ? Math.min(want, hoodLift + dt / 0.8) : Math.max(want, hoodLift - dt / 0.8);
}
// the car's soft shadow on the workshop floor: its footprint and the four tyre patches
const wheelU = new Float32Array(16);
function contactShadow() {
  const b = scene && frame ? scene.player : null;
  if (!b || !b.wheels || !b.vis || !b.vis.local || (screen === 'garage' && garageView === 'frame')) { gl.uniform4f(U.carB, 0, 0, 0, 0); return; }
  const vis = b.vis;
  if (!vis.foot) {
    let x0 = 1e9, x1 = -1e9, z0 = 1e9, z1 = -1e9;
    for (let i = 0; i < vis.interior; i++) { x0 = Math.min(x0, vis.local[i * 3]); x1 = Math.max(x1, vis.local[i * 3]); z0 = Math.min(z0, vis.local[i * 3 + 2]); z1 = Math.max(z1, vis.local[i * 3 + 2]); }
    vis.foot = [(x0 + x1) / 2, (z0 + z1) / 2, (x1 - x0) / 2 * 0.86, (z1 - z0) / 2 * 0.94];
  }
  const cf = carFrame(b), F = vis.foot, c = add(add(cf.pr, mul(cf.right, F[0])), mul(cf.f, F[1]));
  const fl = Math.hypot(cf.f[0], cf.f[2]) || 1;
  gl.uniform4f(U.car, c[0], c[2], cf.f[2] / fl, -cf.f[0] / fl);
  gl.uniform4f(U.carB, F[2], F[3], 0, 1);
  for (let k = 0; k < 4; k++) {
    const w = b.wheels[k], p = lerp3(P(b, w.i), P(b, w.o), 0.5);
    wheelU[k * 4] = p[0]; wheelU[k * 4 + 1] = p[2]; wheelU[k * 4 + 2] = w.r * 0.85; wheelU[k * 4 + 3] = w.r * 0.85;
  }
  gl.uniform4fv(U.wheel, wheelU);
}

let lastTime = performance.now(), fpsAvg = 60, frameDt = 0.016;
// what each graphics quality buys outdoors: the sun's shadow map (size, reach), grass round the camera (reach, tufts per m²), surface detail
const GFX = [{ shadow: 0, reach: 0, grass: 0, density: 0, detail: 0 }, { shadow: 1536, reach: 45, grass: 26, density: 1.4, detail: 1 }, { shadow: 2560, reach: 62, grass: 40, density: 2.2, detail: 1 }];
let skyBatch = null;
// ---------------------------------------------------------------- after dark
// The map's lights nearest the camera (street lamps, signs, shop fronts, tunnel lights) light everything round them; the
// cars' headlights throw cones ahead; every light source gets a soft glow in the air. Traffic signals change in turn.
const NL = 24, lightP = new Float32Array(NL * 3), lightC = new Float32Array(NL * 3), spotP = new Float32Array(12), spotD = new Float32Array(12), spotC = new Float32Array(12);
function nightLights() {
  const all = MapView.lights(), cx = camTarget[0], cz = camTarget[2], best = [];
  const max = [8, 16, 24][clamp(S.quality | 0, 0, 2)];
  for (const l of all) {
    const dx = l.p[0] - cx, dz = l.p[2] - cz, d2 = dx * dx + dz * dz;
    if (d2 > 140 * 140) continue;
    if (best.length < max) { best.push([d2, l]); best.sort((a, b) => a[0] - b[0]); }
    else if (d2 < best[best.length - 1][0]) { best[best.length - 1] = [d2, l]; best.sort((a, b) => a[0] - b[0]); }
  }
  best.forEach(([, l], i) => { lightP.set(l.p, i * 3); lightC[i * 3] = l.c[0] * l.r * 2.2; lightC[i * 3 + 1] = l.c[1] * l.r * 2.2; lightC[i * 3 + 2] = l.c[2] * l.r * 2.2; });
  // flashing police beacons near the camera take the place of the furthest street lights
  let nl = best.length;
  const near = BEACONS.filter(q => q.on && len(sub(q.p, camPos)) < 90).slice(0, 4);
  near.forEach((q, k) => {
    const i = nl < max ? nl++ : max - 1 - k;
    lightP.set(q.p, i * 3); lightC.set([q.col[0] * 14, q.col[1] * 14, q.col[2] * 14], i * 3);
  });
  gl.uniform1i(U.nl, nl); gl.uniform3fv(U.lp, lightP); gl.uniform3fv(U.lc, lightC);
  // headlights: the player's car and the nearest other car, two lamps each
  let ns = 0;
  const cars = scene && frame && scene.cars ? scene.cars.slice() : [];
  cars.sort((a, b) => (a.player ? -1 : 0) - (b.player ? -1 : 0) || len(sub(P(a, a.ref[0]), camPos)) - len(sub(P(b, b.ref[0]), camPos)));
  for (const b of cars.slice(0, 2)) {
    if (len(sub(P(b, b.ref[0]), camPos)) > 120) continue;
    const cf = carFrame(b), dir = norm(add(cf.f, mul(cf.up, -0.08)));
    // from the car's own headlamps, only those still whole
    for (const lamp of headlamps(b).slice(0, 2)) {
      if (ns >= 4) break;
      spotP.set(add(lamp, mul(cf.f, 0.05)), ns * 3); spotD.set(dir, ns * 3); spotC.set([30, 29, 26], ns * 3); ns++;
      halo(add(lamp, mul(cf.f, 0.12)), [1, 0.96, 0.88], 0.4);
    }
  }
  gl.uniform1i(U.ns, ns); gl.uniform3fv(U.sp, spotP); gl.uniform3fv(U.sd, spotD); gl.uniform3fv(U.sc, spotC);
}
// a soft round glow facing the camera
function halo(p, col, size) {
  const f = norm(sub(camTarget, camPos)), r = norm(cross(f, [0, 1, 0])), u = cross(r, f);
  let prev = add(p, mul(r, size));
  const mid = [col[0], col[1], col[2], 0.55], rim = [col[0], col[1], col[2], 0];
  for (let k = 1; k <= 10; k++) {
    const a = k / 10 * Math.PI * 2, q = add(p, add(mul(r, Math.cos(a) * size), mul(u, Math.sin(a) * size)));
    B.halo.v3(p[0], p[1], p[2], 0, 1, 0, mid); B.halo.v3(prev[0], prev[1], prev[2], 0, 1, 0, rim); B.halo.v3(q[0], q[1], q[2], 0, 1, 0, rim);
    prev = q;
  }
}
// traffic signals: a 30 s cycle per crossing, the two directions in turn (green, amber, red); lamps green, amber, red from the left
function drawSignals(now) {
  const t0 = now / 1000, night = MapView.night;
  for (const s of MapView.signals()) {
    const dx = s.x - camPos[0], dz = s.z - camPos[2];
    if (dx * dx + dz * dz > 160 * 160) continue;
    const t = (t0 + (s.junction * 7.3) % 30) % 30, own = s.group === 0 ? t : (t + 15) % 30;
    const state = own < 12 ? 0 : own < 15 ? 1 : 2;
    const f = [Math.sin(s.yaw), 0, Math.cos(s.yaw)], r = [Math.cos(s.yaw), 0, -Math.sin(s.yaw)];
    const cols = [[0.1, 0.95, 0.75], [1, 0.7, 0.1], [1, 0.12, 0.08]];
    for (let k = 0; k < 3; k++) {
      const o = [s.x + r[0] * (0.4 - k * 0.4) + f[0] * 0.135, s.y, s.z + r[2] * (0.4 - k * 0.4) + f[2] * 0.135];
      const on = k === state, col = on ? [...cols[k], 1] : [cols[k][0] * 0.08, cols[k][1] * 0.08, cols[k][2] * 0.08, 1];
      let prev = null;
      for (let i = 0; i <= 10; i++) {
        const a = i / 10 * Math.PI * 2, q = [o[0] + r[0] * Math.cos(a) * 0.14, o[1] + Math.sin(a) * 0.14, o[2] + r[2] * Math.cos(a) * 0.14];
        if (prev) B.unlit.tri(o, prev, q, col);
        prev = q;
      }
      if (on && night) halo(add(o, mul(f, 0.05)), cols[k], 0.9);
    }
  }
}

// the sun's shadow map: the scenery and the cars, seen from the sun round the camera's point of interest
function shadowPass(g) {
  if (!g.shadow || indoor()) { gl.uniform1i(U.shadowOn, 0); gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, SHADOW.dummy); gl.activeTexture(gl.TEXTURE0); return; }
  shadowTarget(g.shadow);
  // centred a little ahead of the camera's target, so what is seen gets the sharpest shadows
  const fw = norm([camTarget[0] - camPos[0], 0, camTarget[2] - camPos[2]]), c = add(camTarget, mul(fw, g.reach * 0.35));
  const m = sunMatrix(c, g.reach, 260, g.shadow);
  gl.useProgram(depthProg);
  gl.uniformMatrix4fv(ULVP, false, m);
  gl.bindFramebuffer(gl.FRAMEBUFFER, SHADOW.fbo);
  gl.viewport(0, 0, g.shadow, g.shadow);
  gl.clear(gl.DEPTH_BUFFER_BIT);
  gl.enable(gl.DEPTH_TEST); gl.depthMask(true); gl.disable(gl.BLEND);
  gl.enable(gl.POLYGON_OFFSET_FILL); gl.polygonOffset(1.6, 3.0);
  MapView.drawCasters();
  B.solid.draw(-1);
  gl.disable(gl.POLYGON_OFFSET_FILL);
  gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  gl.useProgram(prog);
  gl.uniformMatrix4fv(U.svp, false, m);
  gl.uniform1i(U.shadowOn, 1);
  gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, SHADOW.tex); gl.activeTexture(gl.TEXTURE0);
}
// ---------------------------------------------------------------- performance monitor
// Frames are counted over real time (a 1 s window), never averaged as 1/dt: alternating 8 and 50 ms frames are 34 fps,
// while the mean of 1/dt would say 72. Kept alongside: frame times (average, worst, the slowest 1 %), stalls (frames
// over 50 ms) in the last 10 s, the JavaScript time of each frame by section, the GPU time when the browser can measure
// it, and how many physics frames the server delivers per second (what the cars' motion is made of).
const PERF = {
  times: [], t0: 0, frames: 0, fps: 0, avgFps: 0, avgMs: 0, worstMs: 0, lowMs: 0, stalls: [], sec: {}, secAvg: {},
  netFrames: 0, netFps: 0, gpuMs: null, gpu: null, query: null, pending: [],
  mark(name, ms) { this.sec[name] = (this.sec[name] || 0) + ms; },
  frame(now, dt) {
    this.frames++; this.times.push(dt * 1000);
    if (dt > 0.05) this.stalls.push(now);
    while (this.stalls.length && now - this.stalls[0] > 10000) this.stalls.shift();
    if (now - this.t0 >= 1000) {
      const span = (now - this.t0) / 1000;
      this.fps = this.frames / span; this.avgFps = this.avgFps ? this.avgFps * 0.8 + this.fps * 0.2 : this.fps;
      this.netFps = this.netFrames / span;
      const t = this.times.slice().sort((a, b) => a - b);
      this.avgMs = t.reduce((a, b) => a + b, 0) / Math.max(1, t.length);
      this.worstMs = t.length ? t[t.length - 1] : 0; this.lowMs = t.length ? t[Math.floor(t.length * 0.99)] : 0;
      for (const k in this.sec) this.secAvg[k] = this.sec[k] / Math.max(1, this.frames);
      this.sec = {}; this.times = []; this.frames = 0; this.netFrames = 0; this.t0 = now;
    }
  },
  // GPU time of a whole frame (EXT_disjoint_timer_query_webgl2), read back a few frames later
  gpuBegin() {
    if (this.gpu === null) this.gpu = gl.getExtension('EXT_disjoint_timer_query_webgl2') || false;
    if (!this.gpu || this.query) return;
    this.query = gl.createQuery(); gl.beginQuery(this.gpu.TIME_ELAPSED_EXT, this.query);
  },
  gpuEnd() {
    if (!this.gpu || !this.query) return;
    gl.endQuery(this.gpu.TIME_ELAPSED_EXT); this.pending.push(this.query); this.query = null;
    while (this.pending.length) {
      const q = this.pending[0];
      if (!gl.getQueryParameter(q, gl.QUERY_RESULT_AVAILABLE)) break;
      const disjoint = gl.getParameter(this.gpu.GPU_DISJOINT_EXT), ns = gl.getQueryParameter(q, gl.QUERY_RESULT);
      if (!disjoint) this.gpuMs = this.gpuMs === null ? ns / 1e6 : this.gpuMs * 0.9 + ns / 1e6 * 0.1;
      gl.deleteQuery(q); this.pending.shift();
    }
    if (this.pending.length > 6) { gl.deleteQuery(this.pending.shift()); }
  },
};
// ---------------------------------------------------------------- frame pacing
// The server's physics frames arrive when its ticks finish - unevenly when a tick runs long. Drawn as they come, the
// cars move in uneven jumps however fast the browser draws. So each frame gets a presentation time (its arrival, with
// the jitter smoothed out), and the cars are drawn a frame and a half behind the newest one, their nodes interpolated
// between the two frames either side of that moment: the same motion, evenly paced. Only node positions are blended;
// flags, damage and the HUD always come from the newest frame. A body that jumped (a reset, the tow truck's lift)
// is not smeared across the jump.
const SNAP = {
  buf: [], iv: 1000 / 60, last: 0, out: null,
  reset() { this.buf = []; this.out = null; this.last = 0; },
  push(f, at) {
    const prev = this.buf[this.buf.length - 1];
    let pt = at;
    if (prev) {
      this.iv = clamp(this.iv * 0.9 + (at - this.last) * 0.1, 8, 120);
      const predicted = prev.pt + this.iv;
      pt = Math.abs(at - predicted) > 120 ? at : predicted + (at - predicted) * 0.12;
      pt = Math.max(pt, prev.pt + 1);
    }
    this.last = at;
    this.buf.push({ f, pt });
    if (this.buf.length > 5) this.buf.shift();
  },
  sample(now) {
    const n = this.buf.length;
    if (!n || !scene) return null;
    const rt = now - this.iv * 1.5 - 4;
    let a = null, b = null;
    for (let i = n - 1; i > 0; i--) if (this.buf[i - 1].pt <= rt && rt <= this.buf[i].pt) { a = this.buf[i - 1]; b = this.buf[i]; break; }
    if (!a) return rt > this.buf[n - 1].pt ? this.buf[n - 1].f : this.buf[0].f;
    const t = (rt - a.pt) / Math.max(1e-3, b.pt - a.pt);
    if (!this.out || this.out.length !== b.f.length) this.out = new Float32Array(b.f.length);
    const o = this.out, fa = a.f, fb = b.f;
    o.set(fb);
    for (const body of scene.bodies) {
      const s0 = body.off, s1 = body.off + body.nodes * 3;
      const dx = fb[s0] - fa[s0], dy = fb[s0 + 1] - fa[s0 + 1], dz = fb[s0 + 2] - fa[s0 + 2];
      if (dx * dx + dy * dy + dz * dz > 9) continue;          // jumped: show where it is now
      for (let i = s0; i < s1; i++) o[i] = fa[i] + (fb[i] - fa[i]) * t;
    }
    return o;
  },
};

const timed = (name, fn) => { const t = performance.now(); const r = fn(); PERF.mark(name, performance.now() - t); return r; };

function render(now) {
  const rawDt = (now - lastTime) / 1000, dt = Math.min(0.1, rawDt); lastTime = now; frameDt = dt; FRAME++;
  PERF.frame(now, rawDt);
  fpsAvg = PERF.fps || fpsAvg;
  PERF.gpuBegin();
  const scale = (S.scale / 100) * (S.quality === 0 ? 0.75 : 1) * Math.min(window.devicePixelRatio || 1, S.quality === 2 ? 2 : 1.5);
  const w = Math.round(canvas.clientWidth * scale), h = Math.round(canvas.clientHeight * scale);
  if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
  blinkOn = indicator !== 0 && (now % 667) < 333;   // 1.5 Hz, like a real flasher relay
  if (blinkOn !== lastBlink) { lastBlink = blinkOn; if (indicator) sound.tick(blinkOn); }
  sendInput(dt);
  if (S.smooth) { const f = timed('interp', () => SNAP.sample(now)); if (f) frame = f; }
  presentation(dt, now);
  timed('build', () => build(now));          // skins the cars first: the cockpit camera sits on a vertex of the model
  updateCamera(dt);
  gl.viewport(0, 0, w, h);
  const inside = indoor();
  if (inside) gl.clearColor(0.04, 0.04, 0.045, 1); else gl.clearColor(0.62, 0.69, 0.78, 1);
  gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
  gl.enable(gl.DEPTH_TEST); gl.disable(gl.CULL_FACE);
  gl.uniformMatrix4fv(U.vp, false, viewProj(camPos, camTarget, camUp, camMode === 1 && screen === 'hud' ? Math.max(S.fov, 70) : inside && screen === 'garage' && garageView === 'cabin' ? Math.max(S.fov, 68) : S.fov, w / h));
  gl.uniform3fv(U.eye, camPos); gl.uniform3fv(U.sun, SUN); gl.uniform1f(U.fog, MapView.active ? 1900 : 420);
  gl.uniform1i(U.indoor, inside ? 1 : 0);
  // day or night: the sun or the moon, how bright, and after dark the lights round the camera
  const night = !inside && MapView.active && MapView.night;
  SUN = night ? MOON : DAY_SUN; gl.uniform3fv(U.sun, SUN);
  gl.uniform1i(U.night, night ? 1 : 0); gl.uniform1f(U.expo, night ? 2.6 : 1);
  // winter overcast: the sun only lights through the cloud - dim, white, nearly shadowless; the fog closes in
  const overcast = !inside && MapView.active && MapView.sky === 'winter';
  gl.uniform1f(U.overcast, overcast ? 1 : 0);
  if (night) gl.uniform3f(U.sunCol, 0.05, 0.06, 0.1); else if (overcast) gl.uniform3f(U.sunCol, 1.3, 1.32, 1.38); else gl.uniform3f(U.sunCol, 3.4, 3.2, 2.95);
  if (overcast) gl.uniform1f(U.fog, 650);
  if (night) nightLights(); else gl.uniform1i(U.ns, 0);
  if (matDirty) { gl.uniform4fv(U.mats, MAT_TABLE); matDirty = false; }
  const gfx = GFX[clamp(S.quality | 0, 0, 2)];
  gl.uniform1f(U.time, now / 1000); gl.uniform1i(U.detail, gfx.detail); gl.uniform1f(U.vegR, gfx.grass);
  if (!inside && MapView.active) timed('vegetation', () => MapView.updateVegetation(camPos, gfx.grass, gfx.density));
  timed('shadows', () => shadowPass(gfx));
  gl.viewport(0, 0, w, h);
  if (inside) { gl.uniform1i(U.nl, Garage.count); gl.uniform3fv(U.lp, Garage.LP); gl.uniform3fv(U.lc, Garage.LC); contactShadow(); }
  else { if (!night) gl.uniform1i(U.nl, 0); gl.uniform4f(U.carB, 0, 0, 0, 0); }
  gl.disable(gl.BLEND); gl.depthMask(true);
  if (inside) Garage.draw();
  else {
    // the sky first, behind everything
    if (!skyBatch) skyBatch = SKYBOX();
    gl.depthMask(false); gl.uniform1f(U.skyR, MapView.active ? 2500 : 600); skyBatch.draw(12); gl.depthMask(true);
    B.ground.draw(1);
  }
  timed('world', () => { MapView.drawOpaque(); if (!inside && gfx.grass) MapView.drawVegetation(); });
  // The shadow is written to the depth buffer, so overlapping shadow triangles darken the road only once.
  gl.enable(gl.BLEND); gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA); gl.depthMask(true); gl.depthFunc(gl.LESS);
  B.shadow.draw(2);
  gl.disable(gl.BLEND); gl.depthMask(true);
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D_ARRAY, LIV.tex);
  timed('cars', () => { B.solid.draw(4); B.unlit.draw(2); B.lines.draw(2, gl.LINES); });
  gl.enable(gl.BLEND); gl.depthMask(false);
  MapView.drawWater();
  B.glass.draw(0);
  panesUpload();
  B.carGlass.draw(4);
  // light sources glow a little in the night air (added on top)
  if (B.halo.n) { gl.blendFunc(gl.SRC_ALPHA, gl.ONE); B.halo.draw(2); gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA); }
  gl.depthMask(true);
  PERF.gpuEnd();
  timed('hud', () => updateHud(now));
  sound.sirens(dt);
  window.__frameMs = (window.__frameMs || 0) * 0.9 + (performance.now() - now) * 0.1;
  measureRender(performance.now() - now);
  requestAnimationFrame(render);
}

// ---------------------------------------------------------------- HUD
let hudClock = 0;
const PART_NAMES = { front_structure: 'Front structure', cabin: 'Cabin', rear_structure: 'Rear structure', hood: 'Hood', trunk: 'Trunk lid', bed: 'Cargo bed',
  bumper_front: 'Front bumper', bumper_rear: 'Rear bumper', engine: 'Engine', radiator: 'Radiator',
  wheel_fl: 'Front left wheel', wheel_fr: 'Front right wheel', wheel_rl: 'Rear left wheel', wheel_rr: 'Rear right wheel',
  gearbox: 'Gearbox', driveshaft: 'Driveshaft', differential: 'Differential', exhaust: 'Exhaust', fuel_tank: 'Fuel tank', skid_plate: 'Skid plate',
  crossmember_f: 'Front crossmember', crossmember_r: 'Rear crossmember' };
function updateHud(now) {
  if (!header || now - hudClock < 90) return;
  hudClock = now;
  const flags = header[4] | 0, running = flags & 1, gear = header[3];
  $('speed').firstChild.nodeValue = Math.abs(header[1]).toFixed(0);
  const redline = scene && scene.player.redline || 6500;
  $('rpmfill').style.width = clamp(header[2] / redline * 100, 0, 100) + '%';
  $('rpmfill').style.background = header[2] > redline * 0.92 ? 'var(--bad)' : 'var(--hazard)';
  // the gear: a manual shows R, N, 1 ... ; the automatic P, R or D with the gear it has chosen
  const manual = (flags & 8192) !== 0, gtxt = gear < 0 ? 'R' : gear === 0 ? 'N' : manual ? String(gear) : flags & 128 ? 'P' : 'D' + gear;
  const gb = $('gearbig');
  if (gb.textContent !== gtxt) { gb.textContent = gtxt; gb.classList.add('flash'); clearTimeout(gb._t); gb._t = setTimeout(() => gb.classList.remove('flash'), 260); }
  gb.style.display = onFoot || passenger ? 'none' : '';
  $('gear').textContent = onFoot ? 'On foot · ' + (header[28] * 3.6).toFixed(0) + ' km/h' + (header[23] === 2 ? ' · knocked down' : '') : Math.round(header[2]) + ' rpm · ' + (manual ? 'manual, ' + (header[34] | 0) + ' gears' : 'automatic') + (flags & 64 ? ' · SLOW MOTION' : '');
  $('hbl').classList.toggle('on', !onFoot && header[33] > 0.1);
  const ign = $('ign');
  ign.textContent = flags & 4096 ? 'STARTING…' : 'ENGINE OFF · I';
  ign.classList.toggle('on', !onFoot && !passenger && (!running || (flags & 4096) !== 0));
  // roof flaps of a stock car standing up: say so, the panel is hard to see from the driver's seat
  const flapsEl = $('flaps'); if (flapsEl) flapsEl.style.display = flags & 256 ? 'block' : 'none';
  $('il').className = 'ind' + (indicator === 1 && blinkOn ? ' on' : ''); $('ir').className = 'ind' + (indicator === 2 && blinkOn ? ' on' : '');
  const lamp = (name, value, cls) => '<div class="lamp ' + cls + '"><span>' + name + '</span><i>' + value + '</i></div>';
  let html = lamp('Engine', running ? (header[5] < 0.7 ? 'damaged ' + Math.round(header[5] * 100) + ' %' : 'running') : (header[5] < 0.15 ? 'destroyed' : 'stalled — E'), running ? (header[5] < 0.7 ? 'warn' : '') : 'bad');
  html += lamp('Cooling', (flags & 2 ? 'leaking · ' : '') + Math.round(header[6]) + ' °C', flags & 2 ? (header[6] > 115 ? 'bad' : 'warn') : '');
  if (flags & 4) html += lamp('Fuel system', 'leaking', 'bad');
  if (flags & 2048 || header[32] < 0.999) html += lamp('Fuel tank', (flags & 2048 ? 'leaking · ' : '') + Math.round(header[32] * 100) + ' % left', header[32] < 0.15 ? 'bad' : 'warn');
  if (flags & 1024) html += lamp('Gearbox', 'smashed — no drive', 'bad');
  else if (flags & 512) html += lamp('Driveshaft / differential', 'broken — no drive to the rear wheels', 'bad');
  if (flags & 8) html += lamp('Intake', 'damaged', 'warn');
  if (flags & 16) html += lamp('Exhaust', 'damaged', 'warn');
  if (header[14] > 0) html += lamp('Engine mounts', header[14] + ' broken', 'warn');
  // the tyres of the car being driven: only the ones that are not as new
  if (scene && frame && scene.cars) {
    const ci = scene.cars.indexOf(scene.player);
    if (ci >= 0) ['Front left', 'Front right', 'Rear left', 'Rear right'].forEach((name, k) => {
      const o = scene.wheelOff + ci * 24 + k * 6, flags = frame[o + 2] | 0;
      if (flags & 2) return;
      const t = tyreState(flags, frame[o + 3]);
      if (t.broken) html += lamp(name + ' wheel', 'rim collapsed', 'bad');
      else if (t.gone) html += lamp(name + ' wheel', 'bare rim · ' + Math.round(t.rim * 100) + ' %', 'bad');
      else if (t.pressure < 0.5) html += lamp(name + ' tyre', 'flat · ' + Math.round(t.health * 100) + ' %', 'bad');
      else if (t.health < 0.97 || t.pressure < 0.97) html += lamp(name + ' tyre', (t.pressure < 0.97 ? 'losing air ' + Math.round(t.pressure * 100) + ' % · ' : '') + Math.round(t.health * 100) + ' %', 'warn');
    });
  }
  if (scene) scene.player.parts.forEach((p, i) => {
    if (i > 23 || !PART_NAMES[p]) return;
    if (header[17] & (1 << i)) html += lamp(PART_NAMES[p], 'torn off', 'bad');
    else if (header[18] & (1 << i) && p !== 'engine') html += lamp(PART_NAMES[p], 'mounts damaged', 'warn');
  });
  html += lamp('Broken beams', header[11] + ' of ' + header[22], header[11] > 0 ? 'warn' : '');
  html += lamp('Peak deceleration', header[7].toFixed(1) + ' g', '');
  html += lamp('Absorbed by deformation', header[10].toFixed(1) + ' kJ', '');
  // the frame rate as frames counted per second of real time, the frame times behind it, and the stalls a player feels
  const P = PERF, fpsCls = P.fps < 30 ? 'bad' : P.fps < 55 ? 'warn' : '';
  html += lamp('FPS', P.fps.toFixed(0) + ' now · ' + P.avgFps.toFixed(0) + ' average', fpsCls);
  html += lamp('Frame time', P.avgMs.toFixed(1) + ' ms · slowest 1 % ' + P.lowMs.toFixed(0) + ' · worst ' + P.worstMs.toFixed(0), P.worstMs > 50 ? 'bad' : P.lowMs > 25 ? 'warn' : '');
  html += lamp('Stalls over 50 ms', P.stalls.length + ' in the last 10 s', P.stalls.length > 2 ? 'bad' : P.stalls.length ? 'warn' : '');
  html += lamp('Physics frames', P.netFps.toFixed(0) + ' /s from the server · ' + header[12].toFixed(1) + ' ms solver' + (S.smooth ? ' · smoothed' : ''), P.netFps < 40 ? 'warn' : '');
  // where the time goes, server and browser: physics per tick (soft bodies, contacts, the race and its drivers), the frame
  // for the browser, garbage collection, and here the drawing itself (average and worst of the last second)
  if (serverPerf) {
    const p = serverPerf;
    html += lamp('Server tick', p.tick.toFixed(1) + ' ms (worst ' + p.worst.toFixed(0) + ') · ' + p.simulated + ' simulated', p.worst > 50 ? 'bad' : p.tick > 12 ? 'warn' : '');
    html += lamp('Bodies · contacts · AI', p.bodies.toFixed(1) + ' · ' + p.contacts.toFixed(1) + ' · ' + p.ai.toFixed(1) + ' ms', '');
    html += lamp('Server memory', p.mb.toFixed(0) + ' MB · GC ' + p.gc0 + '/' + p.gc2 + ' · ' + p.gcPause.toFixed(0) + ' ms', p.gc2 > 0 ? 'warn' : '');
  }
  html += lamp('Browser CPU', renderStats.avg.toFixed(1) + ' ms (worst ' + renderStats.worst.toFixed(0) + ')' + (performance.memory ? ' · ' + (performance.memory.usedJSHeapSize / 1048576).toFixed(0) + ' MB' : ''), renderStats.worst > 50 ? 'bad' : '');
  // the two most expensive parts of the browser's frame, and the GPU's time where the browser measures it
  const top = Object.entries(P.secAvg).sort((a, b) => b[1] - a[1]).slice(0, 2).map(e => e[0] + ' ' + e[1].toFixed(1)).join(' · ');
  html += lamp('Of which', top || '—', '');
  html += lamp('GPU', P.gpuMs !== null ? P.gpuMs.toFixed(1) + ' ms per frame' : 'not measurable in this browser', '');
  $('status').innerHTML = html;
  policeHud();
}
// the speed limit where you are, and the police: speeding, the chase (how far the police car is, being pulled over, getting
// away), the fine, the escape
function policeHud() {
  const lim = $('limit'), w = $('wanted');
  const map = scene && scene.map && screen === 'hud' && !(lastRace && lastRace.phase !== undefined) && header.length >= 50;
  if (!map || header[45] <= 0) { lim.style.display = 'none'; w.style.display = 'none'; return; }
  const limit = Math.round(header[45] / 10) * 10 || Math.round(header[45]), kmh = Math.abs(header[1]);
  lim.style.display = onFoot ? 'none' : 'flex';
  lim.textContent = limit;
  lim.classList.toggle('over', !onFoot && kmh > Math.max(limit + 30, 80));
  const st = header[42] | 0, heat = header[43], dist = header[44];
  let cls = '', t = '', sub = '', bar = 0, barCol = '#ffd23f';
  if (st === 2) {
    cls = 'chase'; t = '🚨 POLICE PURSUIT';
    sub = dist >= 0 ? 'Police car ' + Math.round(dist) + ' m away' : 'The police are on their way';
    if (header[47] > 0.02) { sub = 'Being pulled over…'; bar = header[47]; barCol = '#ff4a3a'; }
    else if (header[46] > 0.02) { sub += ' · losing them'; bar = header[46]; barCol = '#3ddc84'; }
  } else if (st === 3) { cls = 'busted'; t = 'PULLED OVER'; sub = 'Speeding fine #' + (header[48] | 0); }
  else if (st === 4) { cls = 'lost'; t = 'YOU LOST THE POLICE'; sub = 'Keep it down now'; }
  else if (heat > 0.04 && !onFoot) { cls = 'heat'; t = 'SPEEDING'; sub = Math.round(kmh) + ' km/h in a ' + limit + ' zone — slow down before the police notice'; bar = heat; }
  if (!t) { w.style.display = 'none'; return; }
  w.style.display = 'block'; w.className = cls;
  w.children[0].textContent = t; w.children[1].textContent = sub;
  w.children[2].style.display = bar > 0 ? 'block' : 'none';
  w.children[2].firstChild.style.width = Math.round(clamp(bar, 0, 1) * 100) + '%'; w.children[2].firstChild.style.background = barCol;
}
let serverPerf = null;
const renderStats = { avg: 0, worst: 0, sum: 0, n: 0, max: 0, t0: 0 };
function measureRender(ms) {
  renderStats.sum += ms; renderStats.n++; renderStats.max = Math.max(renderStats.max, ms);
  const now = performance.now();
  if (now - renderStats.t0 > 1000) { renderStats.avg = renderStats.sum / Math.max(1, renderStats.n); renderStats.worst = renderStats.max; renderStats.sum = renderStats.n = renderStats.max = 0; renderStats.t0 = now; }
}
let toastTimer = 0;
function toast(text) { const t = $('toast'); t.textContent = text; t.classList.add('on'); clearTimeout(toastTimer); toastTimer = setTimeout(() => t.classList.remove('on'), 1800); }

// ---------------------------------------------------------------- sound (synthesised, no files)
const sirenVoices = new Map();
const sound = (() => {
  let ctx = null, master, eng1, eng2, engGain, engFilter, noiseBuf, squeal, squealGain, crankClock = 0, lastGearSnd = null, lastHb = 0, whistle, whistleGain, lastThrottle = 0;
  function init() {
    if (ctx) return;
    try {
      ctx = new (window.AudioContext || window.webkitAudioContext)();
      master = ctx.createGain(); master.connect(ctx.destination);
      engFilter = ctx.createBiquadFilter(); engFilter.type = 'lowpass'; engGain = ctx.createGain(); engGain.gain.value = 0;
      eng1 = ctx.createOscillator(); eng1.type = 'sawtooth'; eng2 = ctx.createOscillator(); eng2.type = 'square';
      const g2 = ctx.createGain(); g2.gain.value = 0.5;
      eng1.connect(engFilter); eng2.connect(g2); g2.connect(engFilter); engFilter.connect(engGain); engGain.connect(master); eng1.start(); eng2.start();
      noiseBuf = ctx.createBuffer(1, ctx.sampleRate, ctx.sampleRate);
      const d = noiseBuf.getChannelData(0); for (let i = 0; i < d.length; i++) d[i] = Math.random() * 2 - 1;
      whistle = ctx.createOscillator(); whistle.type = 'sine'; whistleGain = ctx.createGain(); whistleGain.gain.value = 0;
      whistle.connect(whistleGain); whistleGain.connect(master); whistle.start();
      squeal = ctx.createBufferSource(); squeal.buffer = noiseBuf; squeal.loop = true;
      const bp = ctx.createBiquadFilter(); bp.type = 'bandpass'; bp.frequency.value = 2100; bp.Q.value = 9;
      squealGain = ctx.createGain(); squealGain.gain.value = 0; squeal.connect(bp); bp.connect(squealGain); squealGain.connect(master); squeal.start();
    } catch (e) { ctx = null; }
  }
  function burst(gain, dur, type, freq) {
    if (!ctx) return;
    const src = ctx.createBufferSource(); src.buffer = noiseBuf; src.playbackRate.value = 0.6 + Math.random() * 0.8;
    const f = ctx.createBiquadFilter(); f.type = type; f.frequency.value = freq;
    const g = ctx.createGain(); g.gain.setValueAtTime(gain, ctx.currentTime); g.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + dur);
    src.connect(f); f.connect(g); g.connect(master); src.start(0, Math.random() * 0.5, dur + 0.05);
  }
  return {
    init,
    frame(h) {
      if (!ctx) return;
      master.gain.value = screen === 'hud' ? S.volume / 100 : 0;
      // the engine's note: firing pulses per revolution from its layout (a six is smoother and higher, a V8 burbles, a boxer rumbles)
      const lay = scene && scene.player.engineLayout || 'i4';
      const CYL = { i3: 1.5, i4: 2, i4t: 2, b4t: 2, i5: 2.5, i6t: 3, v6: 3, d6: 3, v8: 4, v8c: 4, v8q: 4, v8r: 4 };
      const flags = h[4] | 0, running = flags & 1, rpm = h[2], cyl = CYL[lay] || 2;
      const base = Math.max(20, rpm / 60 * cyl);
      eng1.frequency.setTargetAtTime(base, ctx.currentTime, 0.03); eng2.frequency.setTargetAtTime(base * 0.5, ctx.currentTime, 0.03);
      engFilter.frequency.setTargetAtTime(250 + rpm * 0.35 + h[15] * 900, ctx.currentTime, 0.05);
      let g = running ? 0.07 + 0.13 * h[15] : rpm > 50 ? 0.03 : 0;
      if (running && (h[5] < 0.75 || flags & 8) && Math.random() < 0.25) g *= 0.25;      // misfire of a damaged engine
      if (flags & 16) g *= 1.8;                                                           // broken exhaust is loud
      engGain.gain.setTargetAtTime(g, ctx.currentTime, 0.02);
      // a flat four's uneven exhaust: the second voice drifts against the first; a turbo whistles with boost and sighs on lifting off
      eng2.detune.setTargetAtTime(lay === 'b4t' ? 35 : 0, ctx.currentTime, 0.1);
      if (lay.endsWith('t')) {
        whistle.frequency.setTargetAtTime(1800 + rpm * 0.55, ctx.currentTime, 0.08);
        whistleGain.gain.setTargetAtTime(running ? 0.012 * h[15] * Math.min(1, rpm / 4000) : 0, ctx.currentTime, 0.1);
        if (lastThrottle > 0.7 && h[15] < 0.2 && rpm > 3500 && running) burst(0.12, 0.35, 'highpass', 3000);
      } else whistleGain.gain.setTargetAtTime(0, ctx.currentTime, 0.1);
      lastThrottle = h[15];
      // the starter turning the engine over: a compression thump per cylinder pair, and its whine
      if (flags & 4096) {
        crankClock += 1 / 60;
        if (crankClock > 0.085) { crankClock = 0; burst(0.28, 0.07, 'lowpass', 380); burst(0.05, 0.06, 'bandpass', 1900); }
      }
      if (running && !wasRunning) burst(0.4, 0.35, 'lowpass', 520);                       // it catches
      if (!running && wasRunning && rpm > 300) burst(0.12, 0.25, 'lowpass', 200);          // switched off: a last shudder
      wasRunning = !!running;
      // a gear going in: a short mechanical clunk; the handbrake's ratchet as it is pulled up
      const gearNow = h[3] | 0;
      if (gearNow !== lastGearSnd) { if (lastGearSnd !== null) burst(0.18, 0.05, 'bandpass', 1300); lastGearSnd = gearNow; }
      const hb = h[33] || 0;
      if (hb > lastHb + 0.18) { burst(0.07, 0.025, 'highpass', 4200); lastHb = hb; } else if (hb < lastHb) lastHb = hb;
      const dPlastic = h[10] - lastPlastic; lastPlastic = h[10];
      if (dPlastic > 0.05) burst(clamp(dPlastic / 6, 0.08, 1), 0.25 + clamp(dPlastic / 20, 0, 0.5), 'lowpass', 900); // metal crumpling
      if (h[13] > 0) burst(clamp(h[13] / 6, 0.15, 0.8), 0.12, 'bandpass', 2600);                                   // parts snapping
      const braking = ((keys.KeyS || keys.ArrowDown) && h[3] > 0 && Math.abs(h[1]) > 25) || ((h[33] || 0) > 0.5 && Math.abs(h[1]) > 15);
      squealGain.gain.setTargetAtTime(braking ? 0.05 : 0, ctx.currentTime, 0.05);
    },
    // Police sirens: one voice per car with its siren on - the slow wail far off, the fast yelp up close - placed left or
    // right of the listener, quieter with distance, pitched up as the car comes towards you and down as it goes away
    // (Doppler), and muffled when you listen from inside a car.
    sirens(dt) {
      if (!ctx || !scene || !frame) return;
      const live = new Set(), now = ctx.currentTime, inCar = camMode === 1 && screen === 'hud' && !onFoot;
      const camF = norm(sub(camTarget, camPos)), camR = norm(cross(camF, [0, 1, 0]));
      for (const b of scene.cars) {
        const l = carLights(b);
        if (!(l & 32) || screen !== 'hud') continue;
        live.add(b);
        let v = sirenVoices.get(b);
        if (!v) {
          v = { o1: ctx.createOscillator(), o2: ctx.createOscillator(), f: ctx.createBiquadFilter(), lp: ctx.createBiquadFilter(), g: ctx.createGain(), pan: ctx.createStereoPanner ? ctx.createStereoPanner() : null, t: Math.random() * 4, d: null };
          v.o1.type = 'sawtooth'; v.o2.type = 'square'; v.f.type = 'bandpass'; v.f.frequency.value = 1200; v.f.Q.value = 0.7; v.lp.type = 'lowpass'; v.lp.frequency.value = 5000;
          const g2 = ctx.createGain(); g2.gain.value = 0.35; v.g.gain.value = 0;
          v.o1.connect(v.f); v.o2.connect(g2); g2.connect(v.f); v.f.connect(v.lp); v.lp.connect(v.g);
          if (v.pan) { v.g.connect(v.pan); v.pan.connect(master); } else v.g.connect(master);
          v.o1.start(); v.o2.start();
          sirenVoices.set(b, v);
        }
        const p = lerp3(P(b, b.ref[0]), P(b, b.ref[1]), 0.5), d = len(sub(p, camPos));
        // Doppler from how fast the distance changes (smoothed)
        const vr = v.d === null ? 0 : clamp((d - v.d) / Math.max(1e-3, dt), -60, 60);
        v.vr = (v.vr || 0) * 0.85 + vr * 0.15; v.d = d;
        const dop = 343 / (343 + v.vr);
        v.t += dt;
        const yelp = (l & 64) !== 0;
        const ph = yelp ? (v.t % 0.34) / 0.34 : (v.t % 4.4) / 4.4;
        const sweep = yelp ? (ph < 0.5 ? ph * 2 : 2 - ph * 2) : 0.5 - 0.5 * Math.cos(ph * Math.PI * 2);
        const f = (yelp ? 720 + 680 * sweep : 620 + 760 * sweep) * dop;
        v.o1.frequency.setTargetAtTime(f, now, 0.012); v.o2.frequency.setTargetAtTime(f * 1.004, now, 0.012);
        v.lp.frequency.setTargetAtTime(inCar && !b.player ? 1500 : b.player && inCar ? 2600 : 6000, now, 0.1);
        const gain = (b.player ? 0.11 : 0.32) / (1 + Math.pow(d / 14, 1.35));
        v.g.gain.setTargetAtTime(gain, now, 0.05);
        if (v.pan) v.pan.pan.setTargetAtTime(b.player ? 0 : clamp(dot(norm(sub(p, camPos)), camR) * 0.85, -0.85, 0.85), now, 0.05);
      }
      for (const [b, v] of sirenVoices) {
        if (live.has(b)) continue;
        v.g.gain.setTargetAtTime(0, now, 0.08);
        const o1 = v.o1, o2 = v.o2; setTimeout(() => { try { o1.stop(); o2.stop(); } catch (e) { /* stopped */ } }, 600);
        sirenVoices.delete(b);
      }
    },
    tick(on) { burst(0.12, 0.03, 'highpass', on ? 3200 : 2400); },
    crack() { burst(0.2, 0.08, 'highpass', 5000); },
    bang() { burst(0.7, 0.18, 'lowpass', 900); },
    glass() { burst(0.45, 0.35, 'highpass', 3800); },
    // laminated glass cracking: a sharp crack and a dull knock (the plastic layer takes the blow), quieter far away
    glassCrack(dist, sev) {
      if (!ctx) return;
      const k = 1 / (1 + Math.pow((dist || 0) / 10, 1.4));
      burst(0.5 * k * (0.5 + sev), 0.05, 'highpass', 4200); burst(0.25 * k, 0.12, 'bandpass', 1400);
      for (let i = 0; i < 3; i++) setTimeout(() => burst(0.12 * k, 0.025, 'highpass', 5500 + Math.random() * 2500), 20 + Math.random() * 90);
    },
    // tempered glass letting go: a bang, then the pieces raining down - many tiny bright ticks, thinning out
    glassShatter(dist, area) {
      if (!ctx) return;
      const k = 1 / (1 + Math.pow((dist || 0) / 12, 1.4)), n = Math.round(clamp(area * 60, 14, 46));
      burst(0.75 * k, 0.09, 'highpass', 2600); burst(0.35 * k, 0.2, 'bandpass', 900);
      for (let i = 0; i < n; i++) {
        const at = 80 + Math.pow(Math.random(), 1.8) * 900;
        setTimeout(() => {
          const o = ctx.createOscillator(), g = ctx.createGain(), f = 3200 + Math.random() * 6000;
          o.type = 'sine'; o.frequency.value = f; g.gain.setValueAtTime(0.05 * k * (0.4 + Math.random()), ctx.currentTime); g.gain.exponentialRampToValueAtTime(0.0005, ctx.currentTime + 0.03 + Math.random() * 0.05);
          o.connect(g); g.connect(master); o.start(); o.stop(ctx.currentTime + 0.1);
          if (Math.random() < 0.5) burst(0.06 * k, 0.03, 'highpass', 6000);
        }, at);
      }
    },
  };
})();

// ---------------------------------------------------------------- network
// a race on a speedway: countdown, position, laps, the leaders, the caution flag, and the results at the end
const ordinal = n => { if (n === undefined || n === null) return '—'; const t = n % 100, s = t >= 11 && t <= 13 ? 'th' : ['th', 'st', 'nd', 'rd'][n % 10] || 'th'; return n + s; };
const lapTime = t => t === null || t === undefined ? '—' : Math.floor(t / 60) + ':' + (t % 60).toFixed(2).padStart(5, '0');
const RACE_MSG = {
  'police.pursuit': 'POLICE! You were caught speeding — stop and get pulled over, or try to lose them',
  'police.backup': 'A second police car has joined the chase', 'police.busted': 'Pulled over: you got a speeding fine',
  'police.lost': 'You lost the police', 'race.go': 'GO!', 'race.caution': 'Yellow flag: wreck on the track, no passing', 'race.green': 'Green flag: back to racing!',
  'race.final_lap': 'Final lap!', 'race.finished': 'Checkered flag!', 'race.best_lap': 'Fastest lap!',
  'race.pit_enter': 'Pit road: 60 km/h speed limit. Stop in your box for service.', 'race.pit_speeding': 'Speeding on pit road: 5 s penalty',
  'race.pit_service': 'The crew is working: body repair, fresh tires…', 'race.pit_done': 'Service complete — the car is as good as new',
  'race.tow_called': 'Tow truck called. Drive off and the call is cancelled', 'race.tow_coming': 'The tow truck is on its way…',
  'race.tow_hooked': 'The tow truck has hooked your car and is taking it to the pits', 'race.tow_repair': 'Repairs in the pit box: a couple more seconds…',
  'race.tow_ready': 'Repaired! Leave pit road (60 km/h) and rejoin the race',
  'race.overheat': 'Engine overheating! Ease off and pit for repairs', 'race.stalled': 'Engine stalled — press I to restart',
  'gear.grind': 'Crunch! Stop the car before changing direction', 'gear.overrev': 'That gear would over-rev the engine', 'gear.none': 'No such gear in this gearbox',
  'engine.dead': 'The engine is finished — it will not start', 'engine.nostart': 'The engine turns over but will not start',
  'race.engine_dead': 'Engine failure — you are out of the race. The tow truck is on its way',
  'race.tyre': 'Tyre damage! Bring it in for new tyres',
  'ride.in': 'You are in the back seat. F to get out', 'ride.out': 'You got out of the back', 'ride.jammed': 'That rear door is jammed shut',
  'recover.on': 'Recovery: car hooked. WASD move · Q/E turn · Z/X lower/raise · M set it down',
  'recover.release': 'Setting the car down on its wheels', 'recover.none': 'No car within 14 m to hook', 'recover.taken': 'That car belongs to another driver in the race',
  'foot.out': 'You got out. F next to a car to get in', 'foot.in': 'You are in. W to drive off', 'foot.moving': 'Stop the car before getting out',
  'foot.blocked': 'No room to open a door here', 'foot.none': 'No car within reach', 'foot.taken': 'That car belongs to another driver in the race',
  'foot.busy': 'That tow truck is on a job', 'foot.towed': 'The car is on the tow truck hook', 'foot.moving_car': 'That car is moving' };
// messages with a car number after the colon
const RACE_MSG_N = { 'race.tow_ai': n => 'Tow truck heading to car #' + n, 'race.tow_back': n => 'Car #' + n + ' is repaired and rejoins the race',
  'race.retired': n => 'Car #' + n + ' is out of the race', 'race.overheat_ai': n => 'Car #' + n + ' is overheating and heading for the pits',
  'race.pit_ai': n => 'Car #' + n + ' is in its pit box: engine and cooling repairs', 'race.engine_fixed': n => 'Car #' + n + ': engine repaired, back on track',
  'race.engine_dead_ai': n => 'Car #' + n + ': engine failure', 'race.tyre_ai': n => 'Car #' + n + ' has a tyre down and is heading for the pits' };
let raceDone = false, lastRace = null;
function shortName(c) { return c.player ? (S.livery && S.livery.name ? S.livery.name + ' (you)' : 'You') : (c.name || c.team || ''); }
function showRace(m) {
  lastRace = m;
  if (!scene || !m.me) return;
  const inRace = screen === 'hud';
  // countdown
  const cd = $('countdown');
  if (m.phase === 0 && inRace) { cd.style.display = 'block'; cd.textContent = Math.max(1, Math.ceil(m.countdown - 0.05)); }
  else cd.style.display = 'none';
  $('flag').style.display = m.caution && inRace && m.phase === 1 ? 'block' : 'none';
  const me = m.me, total = m.cars.length;
  let html = '<b>' + scene.title + '</b><br>';
  html += '<span style="font-size:22px;font-weight:800">P' + me.pos + '</span> of ' + total + ' · Lap ' + me.lap + ' / ' + m.laps + (m.laps - me.lap > 0 ? ' (' + (m.laps - me.lap) + ' to go)' : '') + '<br>';
  html += 'Current ' + lapTime(me.lapTime) + ' · last ' + lapTime(me.last) + ' · best ' + lapTime(me.best);
  if (me.draft > 0.08) html += '<br><span style="color:var(--ok)">Drafting: −' + Math.round(me.draft * 100) + ' % drag</span>';
  if (me.pit) html += '<br><span style="color:var(--hazard)">PIT ROAD' + (me.service > 0 ? ' · service ' + me.service.toFixed(1) + ' s' : '') + '</span>';
  if (me.penalty > 0) html += '<br>Penalty: ' + me.penalty + ' s';
  if (me.engine === 'hot') html += '<br><span style="color:var(--bad)">ENGINE HOT ' + me.temp + ' °C · coolant ' + Math.round(me.coolant * 100) + ' % — pit now</span>';
  else if (me.engine === 'dead') html += '<br><span style="color:var(--bad)">ENGINE FAILED — wait for the tow truck</span>';
  else if (me.engine === 'stalled') html += '<br><span style="color:var(--hazard)">Engine stalled — I to restart</span>';
  $('test').innerHTML = html;
  // standings tower: the leaders, and the cars around the player
  const rows = [], idx = m.cars.findIndex(c => c.player);
  m.cars.forEach((c, i) => { if (i < 6 || Math.abs(i - idx) <= 2) rows.push(c); });
  let tw = '', prev = -1;
  rows.forEach(c => {
    const i = m.cars.indexOf(c);
    if (prev >= 0 && i > prev + 1) tw += '<div class="r"><span class="p">…</span></div>';
    const gap = i === 0 ? 'leader' : c.down > 0 ? '+' + c.down + ' lap' + (c.down > 1 ? 's' : '') : c.gap !== null ? '+' + c.gap.toFixed(1) : '';
    tw += '<div class="r' + (c.player ? ' me' : '') + '"><span class="p">' + c.pos + '</span><span class="n">#' + c.num + '</span><span class="d">' + shortName(c) + (c.state === 'retired' ? ' (out)' : c.state === 'tow' ? ' (tow truck)' : c.engine === 'dead' ? ' (engine)' : c.pitting ? ' (pitting)' : '') + '</span><span class="g">' + gap + '</span></div>';
    prev = i;
  });
  const tower = $('tower'); tower.style.display = inRace ? 'block' : 'none'; tower.innerHTML = tw;
  $('hint').style.display = inRace ? 'none' : '';
  (m.messages || []).forEach(k => {
    if (RACE_MSG[k]) { toast(RACE_MSG[k]); return; }
    const i = k.indexOf(':');
    if (i > 0 && RACE_MSG_N[k.slice(0, i)]) toast(RACE_MSG_N[k.slice(0, i)](k.slice(i + 1)));
  });
  // the player has finished: the results
  const mine = m.cars.find(c => c.player);
  if (mine && mine.state === 'finished' && !raceDone) { raceDone = true; setTimeout(() => showResults(m), 1500); }
}
function showResults(m) {
  const mine = m.cars.find(c => c.player), key = 'record_' + m.track + '_' + m.laps;
  let rec = {};
  try { rec = JSON.parse(localStorage.getItem(key) || '{}'); } catch (e) { /* storage unavailable */ }
  const newBest = rec.best === undefined || mine.best < rec.best, newPos = rec.pos === undefined || mine.pos < rec.pos;
  const before = { ...rec };
  if (newBest) rec.best = mine.best;
  if (newPos) rec.pos = mine.pos;
  rec.races = (rec.races || 0) + 1;
  try { localStorage.setItem(key, JSON.stringify(rec)); } catch (e) { /* ignore */ }
  $('rtitle').textContent = 'Results: ' + scene.title;
  $('rsummary').innerHTML = 'You finished <b>' + ordinal(mine.pos) + '</b> of ' + m.cars.length + ' · best lap <b>' + lapTime(mine.best) + '</b>' +
    (before.best !== undefined ? ' (your record on this track ' + lapTime(before.best) + (newBest ? ' — <span style="color:var(--ok)">new record!</span>' : '') + ')' : ' — your first result on this track') +
    '<br>Best finish in ' + m.laps + '-lap races: ' + ordinal(rec.pos) + ' · races run: ' + rec.races + ' · overtakes this race: ' + m.overtakes;
  let t = '<tr><th>Pos</th><th>No.</th><th>Driver</th><th>Team</th><th>Laps</th><th>Time / gap</th><th>Best lap</th><th>Status</th></tr>';
  const leader = m.cars[0];
  m.cars.forEach(c => {
    const time = c === leader && c.total !== null ? lapTime(c.total) : c.state === 'finished' && c.total !== null && leader.total !== null ? '+' + (c.total - leader.total).toFixed(2) + ' s' : c.down > 0 ? '+' + c.down + (c.down > 1 ? ' laps' : ' lap') : '—';
    t += '<tr' + (c.player ? ' class="me"' : '') + '><td>' + c.pos + '</td><td>#' + c.num + '</td><td>' + shortName(c) + '</td><td>' + (c.team || '') + '</td><td>' + c.laps + '</td><td>' + time + '</td><td>' + lapTime(c.best) + '</td><td>' +
      (c.state === 'finished' ? 'finished' : c.state === 'retired' ? 'out' : c.state === 'tow' ? 'with the tow truck' : 'running') + '</td></tr>';
  });
  $('rtable').innerHTML = t;
  show('results');
}

function connect() {
  ws = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws');
  ws.binaryType = 'arraybuffer';
  ws.onopen = () => start('showroom');
  ws.onmessage = e => {
    if (typeof e.data === 'string') {
      const m = JSON.parse(e.data);
      if (m.type === 'scene') setScene(m); else if (m.type === 'race') showRace(m);
      else if (m.type === 'marks') addMarks(m.m);
      else if (m.type === 'perf') serverPerf = m;
      else if (m.type === 'notice') (m.keys || []).forEach(k => { if (RACE_MSG[k] && screen === 'hud') toast(RACE_MSG[k]); });
      return;
    }
    const f = new Float32Array(e.data);
    if (!scene || f.length !== scene.frameLen) return; // frame of a previous scene
    PERF.netFrames++;
    SNAP.push(f, performance.now());
    header = f; sound.frame(f);
    if (!frame || !S.smooth) frame = f;
    footState();
  };
  ws.onclose = () => { if (screen !== 'quit') $('offline').style.display = 'flex'; };
}
const send = o => { if (ws && ws.readyState === 1) ws.send(JSON.stringify(o)); };

// follows the server: on foot or driving, and which car the player is in now
function footState() {
  const was = onFoot, wasP = passenger;
  onFoot = header[23] > 0;
  passenger = !onFoot && ((header[4] | 0) & 16384) !== 0;
  rideRight = ((header[4] | 0) & 32768) !== 0;
  // into the back seat: look from it; out again: the camera the player had before
  if (passenger !== wasP) {
    camFrom = { pos: camPos, target: camTarget, up: camUp }; camBlend = 0;
    if (passenger) { camBeforeRide = camMode; camMode = 1; } else if (camBeforeRide >= 0) { camMode = camBeforeRide; camBeforeRide = -1; }
  }
  if (onFoot && !walkInit) { walkYaw = header[27]; walkPitch = 0.3; walkInit = true; }
  if (!onFoot) walkInit = false;
  if (onFoot !== was) {
    camFrom = { pos: camPos, target: camTarget, up: camUp }; camBlend = 0;
    if (onFoot) { lastWalk = ''; if (camMode === 1) footCam = 1; }
    else { lastInput = ''; if (document.pointerLockElement) document.exitPointerLock(); }
  }
  const idx = header[29] | 0, now = scene.bodies[idx];
  if (now && now.car && now !== scene.player) {
    for (const x of scene.bodies) x.player = x === now;
    scene.player = now; indicator = 0;
  }
  // the prompt in the middle of the screen
  const el = $('foot');
  let html = '';
  if (screen === 'hud' && scene.scenario !== 'showroom') {
    if (onFoot) {
      const near = scene.bodies[header[30] | 0];
      if (header[30] >= 0 && near) {
        const title = near.title || near.car, why = header[31] | 0;
        html = why === 0 ? (header[36] > 0 ? '<kbd>F</kbd>Get in the back: ' : '<kbd>F</kbd>Get in: ') + title : why === 1 ? title + ' — another driver\'s car' : why === 2 ? 'Tow truck on a job' : why === 3 ? 'On the tow truck hook' : title + ' is moving';
      } else html = header[23] === 2 ? 'Knocked down!' : 'On foot · <kbd>W</kbd>walk <kbd>Shift</kbd>run · click the view to look around';
    } else if (passenger) html = Math.abs(header[1]) < 2 ? 'Rear seat · <kbd>F</kbd>Get out · <kbd>C</kbd>camera' : 'Rear seat';
    else if (Math.abs(header[1]) < 2 && !(lastRace && lastRace.phase === 0)) html = '<kbd>F</kbd>Get out';
  }
  if (el._h !== html) { el._h = html; el.innerHTML = html; el.style.display = html ? 'block' : 'none'; }
}
function start(scenario, car) {
  send({ t: 'start', car: car || S.car, scenario, speed: S.speed, hz: S.hz, sens: S.sens / 100, traffic: S.traffic, police: S.police, field: S.field, laps: S.laps, livery: S.livery, manual: S.manual });
  raceDone = false; lastRace = null; indicator = 0; onFoot = false; passenger = false;
}

let steer = 0, handbrake = 0, jumpHeld = false;
let lastWalk = '';
let lastRcv = '';
function sendInput(dt) {
  if (header && header[37] >= 0 && header[41] === 1 && screen === 'hud') {
    // the recovery hook: WASD along the ground relative to the view, Q/E turn the car, Z/X lower and raise it
    const fwd = ((keys.KeyW || keys.ArrowUp) ? 1 : 0) - ((keys.KeyS || keys.ArrowDown) ? 1 : 0), side = ((keys.KeyD || keys.ArrowRight) ? 1 : 0) - ((keys.KeyA || keys.ArrowLeft) ? 1 : 0);
    const cf = norm([camTarget[0] - camPos[0], 0, camTarget[2] - camPos[2]]), cr = [cf[2], 0, -cf[0]];
    const x = cf[0] * fwd + cr[0] * side, z = cf[2] * fwd + cr[2] * side, y = (keys.KeyX ? 1 : 0) - (keys.KeyZ ? 1 : 0), yaw = (keys.KeyE ? 1 : 0) - (keys.KeyQ ? 1 : 0);
    const msg = [x, z, y, yaw].map(v => v.toFixed(2)).join('|');
    if (msg !== lastRcv) { lastRcv = msg; send({ t: 'rcv', x, z, y, yaw }); }
    if (onFoot) { const m = '0|0|' + walkYaw.toFixed(2); if (m !== lastWalk) { lastWalk = m; send({ t: 'walk', f: 0, s: 0, run: 0, yaw: +walkYaw.toFixed(3) }); } }
    return;
  }
  if (onFoot) {
    const active = screen === 'hud';
    const turn = active && camMode !== 2 ? ((keys.KeyD || keys.ArrowRight) ? 1 : 0) - ((keys.KeyA || keys.ArrowLeft) ? 1 : 0) : 0;
    walkYaw += turn * 2.4 * dt;
    const fw = active ? ((keys.KeyW || keys.ArrowUp) ? 1 : 0) - ((keys.KeyS || keys.ArrowDown) ? 1 : 0) : 0, run = active && (keys.ShiftLeft || keys.ShiftRight) ? 1 : 0;
    // Space on foot: a jump (sent once per press; the server decides whether the walker can jump)
    const jumpKey = active && keys.Space, jump = jumpKey && !jumpHeld ? 1 : 0; jumpHeld = jumpKey;
    const msg = fw + '|' + run + '|' + walkYaw.toFixed(2);
    if (msg !== lastWalk || jump) { lastWalk = msg; send({ t: 'walk', f: fw, s: 0, run, yaw: +walkYaw.toFixed(3), jump }); }
    steer = 0;
    return;
  }
  const active = screen === 'hud';
  const th = active && (keys.KeyW || keys.ArrowUp) ? 1 : 0, br = active && (keys.KeyS || keys.ArrowDown) ? 1 : 0;
  const want = active ? ((keys.KeyD || keys.ArrowRight) ? 1 : 0) - ((keys.KeyA || keys.ArrowLeft) ? 1 : 0) : 0;
  steer += clamp(want - steer, -dt * 4, dt * 4);                                   // smooth keyboard steering
  // the handbrake lever: Space pulls it up over a quarter of a second, letting go drops it
  handbrake = active && keys.Space ? Math.min(1, handbrake + dt * 4) : Math.max(0, handbrake - dt * 6);
  const msg = th + '|' + br + '|' + steer.toFixed(2) + '|' + handbrake.toFixed(2);
  if (msg !== lastInput) { lastInput = msg; send({ t: 'in', th, br, st: +steer.toFixed(2), hb: +handbrake.toFixed(2) }); }
}

// ---------------------------------------------------------------- screens and input
function show(name) {
  if (name === 'back') name = prevScreen;
  if (name !== 'hud' && name !== 'pause') { $('flag').style.display = 'none'; $('countdown').style.display = 'none'; }
  if (name === 'menu' || name === 'garage') { $('tower').style.display = 'none'; $('hint').style.display = ''; }
  if (name === 'settings' || name === 'controls') prevScreen = screen === 'pause' ? 'pause' : 'menu';
  if (name === 'resume') name = 'hud';
  if (name === 'restart') { start(S.scenario); name = 'hud'; }
  if (name === 'quit') { send({ t: 'quit' }); screen = 'quit'; document.body.innerHTML = '<h2 style="padding:60px;font-family:sans-serif;color:#eee">The game has been closed. You can close this tab.</h2>'; return; }
  const wasGame = screen === 'hud' || screen === 'pause' || (prevScreen === 'pause' && (screen === 'settings' || screen === 'controls'));
  const fromGame = wasGame || !scene || scene.scenario !== 'showroom';
  if ((name === 'menu' || name === 'garage') && (fromGame || scene.player.car !== S.car)) presentScene(() => start('showroom'));
  if (name === 'livery') { openLivery(); if (fromGame || scene.player.car !== liveryCar()) presentScene(() => start('showroom', liveryCar())); else previewLivery(); }
  if (name !== 'hud' && document.pointerLockElement) document.exitPointerLock();
  if (name !== 'hud') { const fe = $('foot'); fe.style.display = 'none'; fe._h = ''; }
  // the presentation camera: every screen has its own framing, reached by easing (or at once behind a fade)
  if (name === 'garage') { if (garageView === 'cabin') { camFrom = { pos: camPos, target: camTarget, up: camUp }; camBlend = 0; } setOrbit({ yaw: 2.45, pitch: 0.2, dist: 6.4 }, fromGame); garageView = 'body'; fillGarage(); }
  if (name === 'menu') setOrbit({ dist: 7.0, pitch: 0.2 }, fromGame);
  if (name === 'livery') setOrbit({ yaw: 2.2, pitch: 0.36, dist: 6.8 }, fromGame);
  if (name === 'hud') { orbitGoal = { ...orbit }; }
  screen = name;
  document.querySelectorAll('.screen').forEach(el => el.classList.toggle('on', el.id === name && (name !== 'hud' || hudVisible)));
  send({ t: 'pause', v: name === 'pause' || (prevScreen === 'pause' && (name === 'settings' || name === 'controls')) ? 1 : 0 });
  $('curcar').textContent = (meta.cars.find(c => c.id === S.car) || {}).title || '';
  $('curteam').textContent = S.livery.team + ' #' + S.livery.num;
}
function play() {
  sound.init(); camMode = 0; camBlend = 1; chaseDir = [0, 0, 1];
  presentScene(() => start(S.scenario)); show('hud');
  const hints = { proving_ground: 'W to accelerate. Wall ahead, pole to the right. A spare car is parked on your left (F to get out).', open_field: 'Open ground: W to accelerate. A spare car is parked on your left.',
    island: 'Isola Serena: W to accelerate. Town, harbour, coast road, mountains.',
    japan: 'Minato-Yama: traffic drives on the LEFT. City, expressway and tunnel, multi-storey car park, mountain pass.',
    russia: 'Zimogorsk in winter: snow and packed-snow roads - brake early, steer gently. Main avenue ploughed. The country road leads to the village.',
    japan_night: 'Night drift lot: Space for the handbrake, throttle to hold the slide. The touge starts at the lot exit.',
    speedway: 'Race at Thunder Valley: you start 10th. Stay in the draft and pass on the straights!', bowl: 'Race at Copperhead Bowl: you start 10th. Close racing — look after the car!' };
  toast(hints[S.scenario] || 'Test started. R to repeat.');
}
function fillGarage() {
  const c = meta.cars.find(x => x.id === S.car) || meta.cars[0];
  if (!c) return;
  $('gname').textContent = c.title; $('gdesc').textContent = c.description;
  $('gspecs').innerHTML = '<span>Mass <b>' + c.mass + ' kg</b></span><span>Torque <b>' + c.torque + ' N·m</b></span><span>Drive <b>' + c.drive + '</b></span><span>Fuel <b>' + c.fuel + '</b></span><span>Gears <b>' + c.gears + '</b></span>';
  ['body', 'hood', 'frame', 'cabin'].forEach(v => $('v' + v).classList.toggle('active', garageView === v));
}
// ---------------------------------------------------------------- team & livery
// The player's team name, car name, number, colours, sponsors and paint scheme, previewed on a NASCAR car in the
// showroom. They are sent with every start and painted on whichever stock car the player races.
let LD = null;
const RACING_IDS = ['stock_classic', 'stock_fastback', 'stock_1998', 'stock_2008', 'stock_modern'];
const liveryCar = () => RACING_IDS.includes(S.car) ? S.car : 'stock_modern';
const hex = c => '#' + c.map(x => Math.round(clamp(x, 0, 1) * 255).toString(16).padStart(2, '0')).join('');
const unhex = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16) / 255);
function openLivery() {
  LD = JSON.parse(JSON.stringify(S.livery));
  const sponsors = meta.sponsors || Object.keys(Livery.SPONSORS);
  const opts = (el, list, cur) => { el.innerHTML = list.map(x => '<option value="' + x.id + '"' + (x.id === cur ? ' selected' : '') + '>' + x.title + '</option>').join(''); };
  opts($('l_sp1'), sponsors.map(x => ({ id: x, title: x + (Livery.SPONSORS[x] ? ' — ' + Livery.SPONSORS[x].tag.toLowerCase() : '') })), LD.sp1);
  opts($('l_sp2'), sponsors.map(x => ({ id: x, title: x + (Livery.SPONSORS[x] ? ' — ' + Livery.SPONSORS[x].tag.toLowerCase() : '') })), LD.sp2);
  opts($('l_design'), Livery.DESIGNS, LD.design);
  fillLivery();
  const car = meta.cars.find(c => c.id === liveryCar());
  $('l_note').textContent = RACING_IDS.includes(S.car) ? 'Painted on your ' + (car ? car.title : 'car') + ' in every race and test.'
    : 'Your livery goes on the NASCAR cars. Preview: ' + (car ? car.title : 'stock car') + ' — pick a NASCAR car in Choose Car to race with it.';
}
function fillLivery() {
  $('l_team').value = LD.team; $('l_name').value = LD.name; $('l_num').value = LD.num;
  $('l_c1').value = hex(LD.c1); $('l_c2').value = hex(LD.c2); $('l_sp1').value = LD.sp1; $('l_sp2').value = LD.sp2; $('l_design').value = LD.design;
  $('l_20').classList.toggle('active', LD.num === 20);
}
function readLivery(changed) {
  LD.team = $('l_team').value.slice(0, 24); LD.name = $('l_name').value.slice(0, 20);
  const n = Math.round(+$('l_num').value);
  if ($('l_num').value !== '' && n >= 0 && n <= 99) LD.num = n;
  LD.c1 = unhex($('l_c1').value); LD.c2 = unhex($('l_c2').value); LD.sp1 = $('l_sp1').value; LD.sp2 = $('l_sp2').value;
  LD.design = $('l_design').value;
  // the special scheme is drawn around the number 20: choosing it takes number 20, another number leaves it
  if (changed === 'l_design' && LD.design === 'twenty') LD.num = 20;
  if (changed === 'l_num' && LD.num !== 20 && LD.design === 'twenty') LD.design = 'classic';
  fillLivery(); previewLivery();
}
function previewLivery() {
  if (!scene || !LD) return;
  const b = scene.player;
  if (!b || !b.livery || !b.vis) return;
  Object.assign(b.livery, { team: LD.team, name: LD.name, num: LD.num, sp1: LD.sp1, sp2: LD.sp2, design: LD.design, c2: LD.c2.slice() });
  b.color = LD.c1.slice();
  bodyColours(b); paintLivery(b);
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D_ARRAY, LIV.tex); gl.generateMipmap(gl.TEXTURE_2D_ARRAY);
}
['l_team', 'l_name', 'l_num', 'l_c1', 'l_c2', 'l_sp1', 'l_sp2', 'l_design'].forEach(id => $(id).addEventListener(id === 'l_num' ? 'change' : 'input', () => readLivery(id)));
$('l_num').addEventListener('input', () => { const n = +$('l_num').value; if ($('l_num').value.length >= 1 && n >= 0 && n <= 99) readLivery('l_num'); });
$('l_20').onclick = () => { LD.num = 20; LD.design = 'twenty'; fillLivery(); previewLivery(); };
$('l_random').onclick = () => {
  const sponsors = meta.sponsors || Object.keys(Livery.SPONSORS), pick = a => a[Math.floor(Math.random() * a.length)];
  const hsv = (h, s2, v) => { const f = n => { const k = (n + h * 6) % 6; return v - v * s2 * Math.max(0, Math.min(k, 4 - k, 1)); }; return [f(5), f(3), f(1)]; };
  const h = Math.random();
  LD.c1 = hsv(h, 0.75, 0.25 + Math.random() * 0.7); LD.c2 = Math.random() < 0.4 ? [0.96, 0.96, 0.96] : hsv((h + 0.45 + Math.random() * 0.1) % 1, 0.8, 0.95);
  LD.sp1 = pick(sponsors); do LD.sp2 = pick(sponsors); while (LD.sp2 === LD.sp1);
  LD.design = pick(Livery.DESIGNS.filter(d => d.id !== 'twenty')).id; LD.num = 1 + Math.floor(Math.random() * 99);
  fillLivery(); previewLivery();
};
$('l_ok').onclick = () => { readLivery(); S.livery = JSON.parse(JSON.stringify(LD)); save(); show('menu'); toast('Livery saved: ' + S.livery.team + ' #' + S.livery.num); };
$('l_cancel').onclick = () => { LD = null; show('menu'); };

// another car: the card's text and the picture fade out together, the new car is fetched behind the fade and presented
let switching = false;
function stepCar(d) {
  if (switching) return;
  switching = true;
  const i = meta.cars.findIndex(c => c.id === S.car); S.car = meta.cars[(i + d + meta.cars.length) % meta.cars.length].id; save();
  $('garage').classList.add('swap');
  veil.after = () => { switching = false; };
  presentScene(() => { start('showroom'); fillGarage(); $('garage').classList.remove('swap'); }, 230);
  setTimeout(() => { switching = false; }, 2500);
}

document.querySelectorAll('[data-go]').forEach(el => el.addEventListener('click', () => { sound.init(); show(el.dataset.go); }));
$('go').onclick = play;
$('ragain').onclick = () => { show('hud'); start(S.scenario); };
$('rdrive').onclick = () => show('hud');
$('prev').onclick = () => stepCar(-1); $('next').onclick = () => stepCar(1);
$('choose').onclick = () => show('menu');
['body', 'hood', 'frame', 'cabin'].forEach(v => $('v' + v).onclick = () => {
  if (v === garageView) return;
  // into or out of the cockpit: one eased move from where the camera is to the new view
  if (v === 'cabin' || garageView === 'cabin') {
    camFrom = { pos: camPos, target: camTarget, up: camUp }; camBlend = 0; camBlendDur = 0.9;
    if (v === 'cabin') setOrbit({ yaw: 0, pitch: 0.2 }, true); else setOrbit({ yaw: 2.45, pitch: 0.2, dist: 6.4 }, true);
  }
  // the structure view swaps the whole skin: a quick dip of the picture hides the swap
  if (v === 'frame' || garageView === 'frame') { veil.el.classList.add('dip'); setTimeout(() => { garageView = v; fillGarage(); veil.el.classList.remove('dip'); }, 180); return; }
  garageView = v; fillGarage();
});

function bindSetting(id, key, fmt, onChange) {
  const el = $(id), out = $(id + 'v');
  el.value = S[key];
  const apply = () => { S[key] = +el.value; if (out) out.textContent = fmt ? fmt(S[key]) : S[key]; save(); if (onChange) onChange(); };
  el.addEventListener('input', apply); apply();
}
bindSetting('s_quality', 'quality'); bindSetting('s_scale', 'scale', v => v + ' %'); bindSetting('s_volume', 'volume', v => v + ' %');
bindSetting('s_sens', 'sens', v => v + ' %'); bindSetting('s_fov', 'fov', v => v + '°'); bindSetting('s_dist', 'dist', v => v + ' m');
bindSetting('s_hz', 'hz');
bindSetting('s_trans', 'manual', null, () => send({ t: 'trans', manual: S.manual })); bindSetting('s_look', 'look'); bindSetting('tspeed', 'speed', v => v + ' km/h'); bindSetting('ttraffic', 'traffic', v => v ? v + ' cars, round you wherever you drive' : 'none'); bindSetting('tpolice', 'police'); bindSetting('tfield', 'field', v => v + ' cars'); bindSetting('tlaps', 'laps', v => v + ' laps');

addEventListener('keydown', e => {
  if (e.repeat) { if (screen === 'hud') e.preventDefault(); return; }
  keys[e.code] = true;
  if (e.code === 'Escape') { if (screen === 'hud') show('pause'); else if (screen === 'pause') show('hud'); else if (screen !== 'menu') show(screen === 'settings' || screen === 'controls' ? 'back' : 'menu'); return; }
  if (screen === 'garage' && (e.code === 'ArrowLeft' || e.code === 'ArrowRight')) { stepCar(e.code === 'ArrowLeft' ? -1 : 1); return; }
  if (screen !== 'hud') return;
  e.preventDefault();
  if (e.code === 'KeyM') send({ t: 'recover' });
  if (e.code === 'KeyF') { if (!onFoot && header && Math.abs(header[1]) > 10) toast('Stop the car before getting out'); else send({ t: 'foot' }); }
  if (e.code === 'KeyC' && onFoot) { camFrom = { pos: camPos, target: camTarget, up: camUp }; camBlend = 0; footCam = 1 - footCam; toast(footCam ? 'Camera: first person' : 'Camera: behind'); }
  else if (e.code === 'KeyC') { camFrom = { pos: camPos, target: camTarget, up: camUp }; camBlend = 0; camMode = (camMode + 1) % 3; toast(['Camera: chase', 'Camera: cockpit', 'Camera: free'][camMode]); }
  if (e.code === 'KeyZ') indicator = indicator === 1 ? 0 : 1;
  if (e.code === 'KeyX') indicator = indicator === 2 ? 0 : 2;
  if (e.code === 'KeyR') { start(S.scenario); toast('Restart'); }
  if (e.code === 'KeyT') { const slow = !((header ? header[4] : 0) & 64); send({ t: 'slow', v: slow ? 1 : 0 }); }
  if (e.code === 'KeyB') showBeams = !showBeams;
  // the ignition, and the gear lever: E / Q one gear up / down (R - N - 1 - 2 ...), or a gear straight away: 1-6, N
  if (e.code === 'KeyI') send({ t: 'ignition' });
  if (e.code === 'KeyL' && !onFoot) {
    if (scene && scene.player && scene.player.car === 'police') { const was = header ? header[49] | 0 : 0; send({ t: 'siren' }); toast(['Beacons on', 'Beacons and siren', 'Beacons off'][was]); }
    else toast('Only a police car has beacons and a siren');
  }
  if (header && !onFoot && (e.code === 'KeyE' || e.code === 'KeyQ' || /^Digit[1-6]$/.test(e.code) || e.code === 'KeyN')) {
    if (!((header[4] | 0) & 8192)) { if (e.code !== 'KeyN' && !/^Digit/.test(e.code)) toast('Automatic gearbox: switch to the manual in Settings to change gear yourself'); }
    else {
      const n = header[34] | 0, g = header[3] | 0;
      const want = e.code === 'KeyE' ? Math.min(n, g + 1) : e.code === 'KeyQ' ? Math.max(-1, g - 1) : e.code === 'KeyN' ? 0 : +e.code.slice(5);
      if (want > n) toast('This car has ' + n + ' gears');
      else if (want !== g) send({ t: 'gear', g: want });
    }
  }
  if (e.code === 'KeyG') { if (lastRace && lastRace.phase === 1) { send({ t: 'tow' }); } else toast('The tow truck only works during a race'); }
  if (e.code === 'KeyH') { hudVisible = !hudVisible; $('hud').classList.toggle('on', hudVisible); }
});
addEventListener('keyup', e => { keys[e.code] = false; });
addEventListener('blur', () => { for (const k in keys) keys[k] = false; });
let drag = false;
canvas.addEventListener('mousedown', () => { drag = true; if (onFoot && screen === 'hud' && canvas.requestPointerLock && !document.pointerLockElement) { try { canvas.requestPointerLock(); } catch (e) { /* not allowed */ } } });
addEventListener('mouseup', () => { drag = false; });
addEventListener('mousemove', e => {
  if (onFoot && screen === 'hud' && camMode !== 2 && (document.pointerLockElement === canvas || drag)) {
    walkYaw += e.movementX * 0.0028; walkPitch = clamp(walkPitch + e.movementY * 0.0024, -1.2, 1.2); return;
  }
  if (!drag || !(screen === 'garage' || screen === 'livery' || screen === 'menu' || (screen === 'hud' && camMode === 2))) return;
  const now = performance.now(), dtm = Math.max(8, now - (lastDrag || now)) / 1000; lastDrag = now;
  orbitGoal.yaw += e.movementX * 0.006; orbitGoal.pitch = clamp(orbitGoal.pitch + e.movementY * 0.005, garageView === 'cabin' && screen === 'garage' ? -0.8 : 0.03, indoor() ? 1.05 : 1.4);
  orbitVel = orbitVel * 0.6 + clamp(e.movementX * 0.006 / dtm, -6, 6) * 0.4;
});
let lastDrag = 0;
canvas.addEventListener('mousedown', () => { orbitVel = 0; lastDrag = performance.now(); });
addEventListener('mouseup', () => { if (performance.now() - lastDrag > 90) orbitVel = 0; });
addEventListener('wheel', e => { if (screen === 'garage' || screen === 'livery' || (screen === 'hud' && camMode === 2)) orbitGoal.dist = clamp(orbitGoal.dist * (1 + Math.sign(e.deltaY) * 0.08), indoor() ? 3.0 : 2.5, indoor() ? 7.8 : 40); }, { passive: true });

// ---------------------------------------------------------------- boot
fetch('/api/meta').then(r => r.json()).then(m => {
  meta = m;
  if (!meta.cars.find(c => c.id === S.car)) S.car = meta.cars[0].id;
  if (!meta.scenarios.find(s => s.id === S.scenario)) S.scenario = meta.scenarios[0].id;
  const list = $('scenarios');
  meta.scenarios.forEach(s => {
    const el = document.createElement('div');
    el.className = 'item' + (s.id === S.scenario ? ' sel' : '');
    el.innerHTML = '<b>' + s.title + '</b><span>' + s.description + '</span>';
    el.onclick = () => { S.scenario = s.id; save(); list.querySelectorAll('.item').forEach(x => x.classList.remove('sel')); el.classList.add('sel'); };
    el.ondblclick = play;
    list.appendChild(el);
  });
  show('menu');
  connect();
  // ?auto=car,scenario,speed[,camera] starts a run straight away (used by the automated checks)
  const auto = new URLSearchParams(location.search).get('auto');
  if (auto) { const a = auto.split(','); S.car = a[0]; S.scenario = a[1]; S.speed = +a[2] || 50; const t = setInterval(() => { if (ws.readyState === 1) { clearInterval(t); play(); camMode = +a[3] || 0; if (a[4]) keys.KeyW = true; } }, 50); }
  const view = new URLSearchParams(location.search).get('screen');
  if (view) setTimeout(() => { show(view); const gv = new URLSearchParams(location.search).get('view'); if (gv) { garageView = gv; fillGarage(); } }, 400);
});
requestAnimationFrame(render);
window.__cam = (yaw, pitch, dist) => { camMode = 2; camBlend = 1; orbit = { yaw, pitch, dist }; };
window.__perf = () => ({ skin: SKIN_STATS, fps: PERF.fps, avgFps: PERF.avgFps, avgMs: PERF.avgMs, worstMs: PERF.worstMs, lowMs: PERF.lowMs, stalls: PERF.stalls.length, netFps: PERF.netFps,
  gpuMs: PERF.gpuMs, cpu: renderStats.avg, sections: PERF.secAvg, server: serverPerf });
window.__state = () => ({ screen, header: header ? Array.from(header.slice(0, 24)) : null, fps: fpsAvg, scene: scene && scene.scenario, verts: B.solid.n,
  map: MapView.id, mapStats: MapView.stats, cars: scene ? scene.cars.length : 0,
  carPos: scene && frame ? scene.cars.map(c => { const f = carFrame(c); return lerp3(f.pr, f.pf, 0.5).map(v => +v.toFixed(1)); }) : [],
  carNames: scene ? scene.cars.map(c => c.car) : [],
  player: scene && frame ? (() => { const f = carFrame(scene.player); return lerp3(f.pr, f.pf, 0.5).map(v => +v.toFixed(2)); })() : null,
  deformed: scene && scene.player.vis ? scene.player.vis.deformed : -1, zones: scene && scene.player.vis && scene.player.vis.zones ? scene.player.vis.zones : [0, 0, 0, 0], panels: scene && scene.player.vis ? scene.player.vis.nt : 0,
  glassBroken: glassCount(() => true),
  glassFront: glassCount((z, mid) => z > mid), glassRear: glassCount((z, mid) => z < mid), glassTotal: glassCount(() => true, true) });
// counts damaged panes ahead of / behind the middle of the car (rest position), to tell the windows apart
function glassCount(where, all) {
  if (!scene || !scene.player.vis) return 0;
  const v = scene.player.vis; let n = 0, lo = 1e9, hi = -1e9;
  for (let t = 0; t < v.nt; t++) if (v.m[t] === 1) { const z = v.v[v.t[t * 3] * 3 + 2]; lo = Math.min(lo, z); hi = Math.max(hi, z); }
  const gp = scene.player.glassPanes, broken = t => gp && v.triPane && v.triPane[t] >= 0 && gp[v.triPane[t]].st > 0;
  for (let t = 0; t < v.nt; t++) if (v.m[t] === 1 && (all || broken(t)) && where(v.v[v.t[t * 3] * 3 + 2], (lo + hi) / 2)) n++;
  return n;
}
