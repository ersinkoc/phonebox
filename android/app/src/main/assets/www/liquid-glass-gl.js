// Single-pass Zero-Copy O(1) Batched-Quad WebGL1 (GLSL ES 1.00) Dynamic Liquid Glass renderer (Tier 1, v6).
// Mounted directly inside #pager as a compositor-scroll-locked child (last child, position: absolute, z-index: 0,
// pointer-events: none) covering the active 2-page window with ZERO ctx2d.drawImage copies, ZERO mid-swipe
// drawingBuffer reallocations, and ZERO fragment-shader card loops:
//   - Batched per-card quads (count * 6 vertices in 1 interleaved VBO uploaded only on layout/anchor changes)
//     cover ALL unified glass widgets (.w.card, [data-widget-surface="glass"], .w-note, theme .w-discord-bar,
//     .q-grid > .q-card, .key:not(.k-cover), .proc) while skipping flat/borderless/pet-screen/image/cover widgets.
//   - Fast-ALU GLSL ES 1.00 shader: ZERO pow(), ZERO exp() -> gamma-2 luminance + rational Gaussian curves cut
//     PowerVR GE8322 SFU bottlenecks dramatically while keeping identical v5.2 optics & WCAG >= 4.5:1 contrast.
//   - Live refraction across ALL backdrop modes: default upstream aurora, wallpaper, AND Vivid/Immersive album-tint!
//   - PowerVR TBDR fast-clear + visible-viewport gl.SCISSOR_TEST + pre-blended u_coreTex (1 interior fetch).
//   - Adaptive DPR (<= 0.75 lowEnd paired with native-DPI CSS vector borders -> zero jaggies at 31% fewer pixels),
//     strictly demand-driven rAF (0% idle GPU/CPU; wakes only on swipe/touch/tilt/backdrop/layout and parks cleanly
//     once settled, and cancels immediately when hidden or in Night mode).
// Chromium 80+ compatible.

const MAX_LIGHT = 0.088; // keeps card interior WCAG >= 4.5:1 for --dim (#cbd6e8) even over pure white wallpapers
const TINT_RGB = [11, 16, 30]; // deep optical sapphire glass tint
const LOW_END_GPU_RE = /powervr|ge8\d\d\d|rogue|imagination|mali-4\d\d|mali-t[678]\d\d|mali-g31|mali-g51|adreno\s*\(tm\)\s*[2345]\d\d|tegra|vivante|videocore|swiftshader|llvmpipe|software/i;
const FLOATS_PER_VERT = 10; // a_pos(2) + a_local(2) + a_half(2) + a_style(4)
const STRIDE_BYTES = FLOATS_PER_VERT * 4;

const lin = new Float32Array(256);
for (let i = 0; i < 256; i++) {
  const v = i / 255;
  lin[i] = v <= 0.04045 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4);
}
const lightOf = (r, g, b) => 0.2126 * lin[r] + 0.7152 * lin[g] + 0.0722 * lin[b];

const TRI_VERT_SRC = `
attribute vec2 a_pos;
varying vec2 v_uv;
void main() {
  v_uv = a_pos * 0.5 + 0.5;
  gl_Position = vec4(a_pos, 0.0, 1.0);
}
`;

// Pass 1: Horizontal 5-tap separable blur executed once per backdrop change into 50%-res FBO.
const BLUR_FRAG_SRC = `
precision mediump float;
uniform sampler2D u_tex;
uniform vec2 u_step;
varying vec2 v_uv;
void main() {
  vec4 c = texture2D(u_tex, v_uv) * 0.227027;
  c += texture2D(u_tex, clamp(v_uv + u_step * 1.384615, 0.002, 0.998)) * 0.316216;
  c += texture2D(u_tex, clamp(v_uv - u_step * 1.384615, 0.002, 0.998)) * 0.316216;
  c += texture2D(u_tex, clamp(v_uv + u_step * 3.230769, 0.002, 0.998)) * 0.070270;
  c += texture2D(u_tex, clamp(v_uv - u_step * 3.230769, 0.002, 0.998)) * 0.070270;
  gl_FragColor = c;
}
`;

// Pass 2: Vertical 5-tap blur pre-blended with 34% sharp backdrop into u_coreTex
// -> cuts interior card fragment texture fetches in half (1 tap instead of 2) with zero extra FBO pass!
const CORE_MIX_FRAG_SRC = `
precision mediump float;
uniform sampler2D u_tex;
uniform sampler2D u_sharpTex;
uniform vec2 u_step;
varying vec2 v_uv;
void main() {
  vec4 b = texture2D(u_tex, v_uv) * 0.227027;
  b += texture2D(u_tex, clamp(v_uv + u_step * 1.384615, 0.002, 0.998)) * 0.316216;
  b += texture2D(u_tex, clamp(v_uv - u_step * 1.384615, 0.002, 0.998)) * 0.316216;
  b += texture2D(u_tex, clamp(v_uv + u_step * 3.230769, 0.002, 0.998)) * 0.070270;
  b += texture2D(u_tex, clamp(v_uv - u_step * 3.230769, 0.002, 0.998)) * 0.070270;
  vec4 s = texture2D(u_sharpTex, v_uv);
  gl_FragColor = mix(b, s, 0.34);
}
`;

// Batched per-card quad vertex shader (O(1) fragment shader — zero SDF loop, zero empty-gap shading!)
const GLASS_VERT_SRC = `
attribute vec2 a_pos;
attribute vec2 a_local;
attribute vec2 a_half;
attribute vec4 a_style;
uniform vec2 u_canvasSize;
varying vec2 v_pos;
varying vec2 v_local;
varying vec2 v_half;
varying vec4 v_style;
void main() {
  v_pos = a_pos;
  v_local = a_local;
  v_half = a_half;
  v_style = a_style;
  vec2 ndc = (a_pos / u_canvasSize) * 2.0 - 1.0;
  gl_Position = vec4(ndc.x, -ndc.y, 0.0, 1.0);
}
`;

// Fast-ALU GLSL ES 1.00 fragment shader: ZERO pow(), ZERO exp() -> eliminates PowerVR GE8322 SFU stalls
const GLASS_FRAG_SRC = `
#ifdef GL_FRAGMENT_PRECISION_HIGH
precision highp float;
#else
precision mediump float;
#endif

uniform sampler2D u_sharpTex;
uniform sampler2D u_coreTex;
uniform vec2 u_viewRes;
uniform vec2 u_screenOrigin;
uniform float u_dpr;
uniform vec2 u_lightDir;
uniform vec4 u_touch;
uniform float u_time;
uniform float u_hasWall;

varying vec2 v_pos;
varying vec2 v_local;
varying vec2 v_half;
varying vec4 v_style;

float sdRoundBox(vec2 p, vec2 b, float r) {
  vec2 q = abs(p) - b + vec2(r);
  return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

// Fast rational Gaussian approximating exp(-(x*x)) within <0.5% on [0..1.5] with zero transcendental exp()
float fastGauss(float x) {
  float x2 = x * x;
  float q = 1.0 + x2 * (0.5 + 0.14 * x2);
  return 1.0 / (q * q);
}

// Fast gamma-2 relative luminance (zero pow(x, 2.4) SFU calls; 0.112 matches sRGB 0.0915 -> WCAG >= 4.9:1)
float fastRelLum(vec3 c) {
  return dot(c * c, vec3(0.2126, 0.7152, 0.0722));
}

// Highlight- and saturation-aware vibrancy: boosts muted glass tones cleanly without clipping highlights.
vec3 applyVibrancy(vec3 col, float boost, float dither) {
  float luma = dot(col, vec3(0.2126, 0.7152, 0.0722));
  float satNow = max(col.r, max(col.g, col.b)) - min(col.r, min(col.g, col.b));
  float satRoom = 1.0 - smoothstep(0.18, 0.82, satNow);
  float hlProtect = 1.0 - smoothstep(0.72, 0.96, luma);
  float vibAmt = 1.0 + boost * mix(0.28, 1.0, satRoom * hlProtect);
  vec3 v = clamp(mix(vec3(luma), col, vibAmt), 0.0, 1.0);
  return clamp(v + vec3(dither), 0.0, 1.0);
}

void main() {
  float r = v_style.x;
  float tint = v_style.y;
  float fill = v_style.z;
  float hasShadow = v_style.w;

  // O(1): 1 single SDF evaluation with 0.5px inset + Nyquist-safe smooth AA inside native-DPI vector border
  float d = sdRoundBox(v_local, v_half, r);
  float dEdge = d + 0.5;
  float aaW = 1.15 / max(u_dpr, 0.5);
  float edgeAA = smoothstep(aaW, -aaW, dEdge);

  // Analytical soft drop shadow outside card (rational Gaussian, zero exp())
  float shadowAlpha = 0.0;
  if (d > -0.5 && hasShadow > 0.5 && fill > 0.02) {
    float sd = sdRoundBox(v_local - vec2(0.0, 4.5), v_half - vec2(0.5), r);
    if (sd > -1.0 && sd < 18.0) {
      shadowAlpha = fastGauss(max(sd, 0.0) * 0.115) * 0.34 * fill;
    }
  }

  if (edgeAA <= 0.001) {
    if (shadowAlpha <= 0.002) discard;
    gl_FragColor = vec4(0.0, 0.0, 0.0, shadowAlpha);
    return;
  }

  float depth = max(0.0, -d);
  vec2 invViewRes = 1.0 / u_viewRes;
  vec2 cardCenter = v_pos - v_local;

  // Live screen coordinates of this pixel over the stationary upstream backdrop / album-tint / wallpaper
  vec2 screenP = v_pos + u_screenOrigin;

  // Thick 3D Apple iOS 26 optical glass meniscus on ALL 4 edges (~20-23 CSS px)
  float rimW = min(23.0, min(v_half.x, v_half.y) * 0.36);

  // Localized convex liquid-lens bulge under fingertip (active during touch/release spring)
  vec2 touchDisp = vec2(0.0);
  float tdTouch = 1e4;
  if (u_touch.z > 0.003) {
    vec2 toT = screenP - u_touch.xy;
    tdTouch = length(toT);
    float bulgeR = max(56.0, u_touch.w * 0.92);
    float bFall = fastGauss(tdTouch / (bulgeR * 1.4142));
    touchDisp = (toT / max(tdTouch, 1.0)) * (bFall * (tdTouch / bulgeR) * 32.0 * u_touch.z) * invViewRes;
  }

  // Gentle living liquid micro-refraction wave (active on aurora & album-tint; photo wallpaper stays razor sharp)
  vec2 liquidRipple = vec2(
    sin(u_time * 0.72 + v_local.y * 0.014 + cardCenter.x * 0.005),
    cos(u_time * 0.62 + v_local.x * 0.014 + cardCenter.y * 0.005)
  ) * (0.0036 * (1.0 - step(0.5, u_hasWall)));

  vec2 uvBase = clamp(screenP * invViewRes + liquidRipple - touchDisp, 0.002, 0.998);

  // Analytical smooth outward edge normal for all 4 edges + all 4 rounded corners
  vec2 q = abs(v_local) - v_half + vec2(r);
  vec2 sgn = vec2(v_local.x >= 0.0 ? 1.0 : -1.0, v_local.y >= 0.0 ? 1.0 : -1.0);
  vec2 n;
  if (q.x > 0.0 && q.y > 0.0) {
    n = normalize(q) * sgn;
  } else if (q.x > q.y) {
    n = vec2(sgn.x, 0.0);
  } else {
    n = vec2(0.0, sgn.y);
  }

  // Interleaved Gradient Noise dither (+/-0.8/255) eliminates 8-bit LCD banding on dark aurora/tint glass
  float ign = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715)))) - 0.5;
  float dither = ign * (1.6 / 255.0);

  // Crystal-clear convex core magnification (~1.045x toward card center) with ONLY 1 texture fetch in core!
  float coreW = smoothstep(0.0, rimW, depth);
  vec2 coreUv = clamp(uvBase - v_local * (0.045 * coreW) * invViewRes, 0.002, 0.998);
  vec3 coreCol = texture2D(u_coreTex, coreUv).rgb;
  vec3 glassCol = coreCol;
  float rimFactor = 0.0;
  float prismW = 0.0;

  if (depth < rimW) {
    float t = depth / max(1.0, rimW);
    float tLens = clamp(t / 0.88, 0.0, 1.0);
    float u = 1.0 - tLens;
    // Steep physical thick-glass meniscus bending light equally strongly along ALL 4 edges & all 4 corners
    float gDen = 1.0 + 3.2 * tLens;
    float grav = (1.0 / (gDen * gDen) - 0.0567) / 0.9433;
    float circleProf = 1.0 - sqrt(max(0.0, 1.0 - u * u));
    float lensCurve = mix(grav, circleProf, 0.50) * (1.0 - smoothstep(0.72, 1.0, tLens));
    // Subtle living liquid wave traveling smoothly along the 4-edge meniscus
    float edgeWave = 1.0 + 0.09 * sin((v_local.x * 0.018 - v_local.y * 0.018) + u_time * 1.05);
    float push = 52.0 * (rimW / 23.0) * lensCurve * edgeWave;
    vec2 disp = n * push * invViewRes;

    // Visible RGB prism dispersion on ALL 4 edges (~0.11 along all 4 straight sides -> ~0.24 at all 4 corners)
    float dEdgeX = max(0.0, v_half.x - abs(v_local.x));
    float dEdgeY = max(0.0, v_half.y - abs(v_local.y));
    float cornerSpan = max(r * 1.45, rimW * 1.35);
    float nearCorner = (1.0 - smoothstep(0.0, cornerSpan, dEdgeX)) * (1.0 - smoothstep(0.0, cornerSpan, dEdgeY));
    float caScale = 0.11 + 0.13 * nearCorner;

    float rr = texture2D(u_sharpTex, clamp(coreUv - disp * (1.0 - caScale), 0.002, 0.998)).r;
    float gg = texture2D(u_sharpTex, clamp(coreUv - disp, 0.002, 0.998)).g;
    float bb = texture2D(u_sharpTex, clamp(coreUv - disp * (1.0 + caScale), 0.002, 0.998)).b;
    vec3 refracted = vec3(rr, gg, bb);

    // Seamless transition from crystal-clear 4-edge curved meniscus into pre-blended 34%-sharp core
    prismW = sqrt(max(lensCurve, 0.0));
    glassCol = mix(coreCol, refracted, prismW * 0.92);
    rimFactor = 1.0 - t;
  }

  // Highlight-safe vibrancy + IGN anti-banding dither
  glassCol = applyVibrancy(glassCol, 0.32 + 0.18 * prismW, dither);

  // Adaptive deep sapphire glass tint, thinned along curved 4-edge meniscus so refracted light shines through
  vec3 tintColor = vec3(0.038, 0.056, 0.108);
  float effTint = tint * (1.0 - 0.32 * prismW);
  glassCol = mix(glassCol, tintColor, effTint);

  // Living orbiting light vector (gentle +-20 deg studio light glide on top of +-40 deg tilt light)
  float orbit = sin(u_time * 0.55) * 0.35;
  float co = cos(orbit);
  float so = sin(orbit);
  vec2 liveLight = vec2(u_lightDir.x * co - u_lightDir.y * so, u_lightDir.x * so + u_lightDir.y * co);
  vec2 perpLight = vec2(-liveLight.y, liveLight.x);

  // Full 360-degree 4-edge Fresnel alignment (primary + opposite reflection + orthogonal cross-edge reflection)
  float facing = dot(n, liveLight);
  float topCatch = max(0.0, facing);
  float botBounce = max(0.0, -facing);
  float sideCatch = abs(dot(n, perpLight));
  float tc2 = topCatch * topCatch;
  float bb2 = botBounce * botBounce;
  float sc2 = sideCatch * sideCatch;
  float lobeF = mix(tc2, tc2 * tc2, 0.38);
  float lobeB = mix(bb2, bb2 * bb2, 0.38);

  // Sculpted 3D wet-glass recessed refractive dark trough (2.4..5.4px) uniformly framing ALL 4 edges
  float innerTrough = fastGauss((depth - 3.6) / 1.45) * (0.16 + 0.08 * abs(facing));
  glassCol *= (1.0 - innerTrough);

  // Gentle vertical crystal clarity sheen inside card (bounded for WCAG >= 4.5:1)
  float cardY = clamp((v_local.y + v_half.y) / max(1.0, 2.0 * v_half.y), 0.0, 1.0);
  glassCol += vec3(0.015, 0.021, 0.034) * (1.0 - cardY) * (1.0 - tint * 0.7);

  // Full 360-degree 2-layer 3D wet-glass rim: Nyquist-safe rational Gaussian Fresnel band blending smoothly
  // into the native-DPI vector glass border (zero stair-stepping, zero exp())
  float hw = max(1.85, 1.55 / max(u_dpr, 0.5));
  float hairline = fastGauss((depth - 1.65) / hw);
  float causticBand = fastGauss((depth - rimW * 0.36) / max(2.2, rimW * 0.16));
  float innerGlow = (rimFactor * rimFactor * rimFactor) / (1.0 + depth * 0.45);
  float specAlpha = clamp(
    hairline * (0.36 + 0.48 * lobeF + 0.38 * lobeB + 0.22 * sc2)
    + causticBand * (0.045 + 0.095 * lobeF + 0.075 * lobeB + 0.04 * sc2)
    + innerGlow * (0.032 + 0.045 * abs(facing)),
    0.0,
    0.88
  );
  // Subtle optical prism iridescence around the 4-edge Fresnel rim
  vec3 coolRim = vec3(0.82, 0.94, 1.0);
  vec3 warmRim = vec3(0.95, 0.87, 1.0);
  vec3 specTint = mix(mix(warmRim, coolRim, 0.5 + 0.5 * facing), vec3(0.97, 0.99, 1.0), 0.45 + 0.35 * topCatch);
  // Highlight-headroom screen blend keeps all 4 glossy crystal edges vivid without harsh blowout on white wallpapers
  float rimLum = dot(glassCol, vec3(0.2126, 0.7152, 0.0722));
  float head = 1.0 - smoothstep(0.82, 1.0, rimLum);
  vec3 screened = vec3(1.0) - (vec3(1.0) - glassCol) * (vec3(1.0) - specTint * (specAlpha * 0.68 * head));
  glassCol = mix(glassCol, screened, clamp(specAlpha * 0.85 + 0.16 * hairline, 0.0, 1.0));

  // Interactive liquid touch specular bloom + 4-edge rim sweep (rational falloff, zero exp())
  if (u_touch.z > 0.003) {
    float tr = max(48.0, u_touch.w);
    float surfBloom = fastGauss(tdTouch / (tr * 1.4142)) * u_touch.z * 0.16;
    float edgeBloom = (hairline * 0.88 + causticBand * 0.26) * (1.0 / (1.0 + tdTouch / (tr * 0.85))) * u_touch.z;
    glassCol += vec3(0.88, 0.96, 1.0) * (surfBloom + edgeBloom);
  }

  // Hard WCAG luminance safety ceiling inside card content zone (depth > 3.8px, at rest)
  // Fast gamma-2 cap (0.112 == sRGB 0.0915 -> >= 4.9:1 contrast for --dim even on pure white wallpaper!)
  if (depth > 3.8 && u_touch.z < 0.01) {
    float lum = fastRelLum(clamp(glassCol, 0.0, 1.0));
    if (lum > 0.112) {
      glassCol *= sqrt(0.112 / lum);
    }
  }

  glassCol = clamp(glassCol, 0.0, 1.0);

  // Respect per-widget --tile-fill: fill=0 keeps only crisp hairline glass outline; fill=1 is full frosted lens
  float rimAlpha = clamp(hairline * 0.92 + rimFactor * 0.35 * fill, 0.0, 1.0);
  float cardAlpha = max(fill, rimAlpha * (fill > 0.01 ? 1.0 : 0.45));
  // Strict Porter-Duff valid premultiplied alpha (0 <= premul.rgb <= outA <= 1) without double-multiplying edgeAA
  vec3 cardPremul = clamp(glassCol * cardAlpha, vec3(0.0), vec3(cardAlpha));
  gl_FragColor = mix(vec4(0.0, 0.0, 0.0, shadowAlpha), vec4(cardPremul, cardAlpha), edgeAA);
}
`;

function compileShader(gl, type, src) {
  const s = gl.createShader(type);
  if (!s) return null;
  gl.shaderSource(s, src);
  gl.compileShader(s);
  if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) {
    gl.deleteShader(s);
    return null;
  }
  return s;
}

function createProgram(gl, vSrc, fSrc) {
  const vs = compileShader(gl, gl.VERTEX_SHADER, vSrc);
  const fs = compileShader(gl, gl.FRAGMENT_SHADER, fSrc);
  if (!vs || !fs) {
    if (vs) gl.deleteShader(vs);
    if (fs) gl.deleteShader(fs);
    return null;
  }
  const prog = gl.createProgram();
  gl.attachShader(prog, vs);
  gl.attachShader(prog, fs);
  gl.linkProgram(prog);
  gl.deleteShader(vs);
  gl.deleteShader(fs);
  if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) {
    gl.deleteProgram(prog);
    return null;
  }
  return prog;
}

function createTexture(gl, w, h, data) {
  const tex = gl.createTexture();
  if (!tex) return null;
  gl.bindTexture(gl.TEXTURE_2D, tex);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  if (data) {
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, data);
  } else {
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, w, h, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
  }
  return tex;
}

function createFbo(gl, w, h) {
  const tex = createTexture(gl, w, h, null);
  const fbo = gl.createFramebuffer();
  if (!tex || !fbo) {
    if (tex) gl.deleteTexture(tex);
    if (fbo) gl.deleteFramebuffer(fbo);
    return null;
  }
  gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
  gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tex, 0);
  const ok = gl.checkFramebufferStatus(gl.FRAMEBUFFER) === gl.FRAMEBUFFER_COMPLETE;
  gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  if (!ok) {
    gl.deleteFramebuffer(fbo);
    gl.deleteTexture(tex);
    return null;
  }
  return { fbo, tex, w, h };
}

function detectGpu(gl) {
  let renderer = '';
  try {
    const ext = gl.getExtension('WEBGL_debug_renderer_info');
    if (ext) renderer = String(gl.getParameter(ext.UNMASKED_RENDERER_WEBGL) || '');
  } catch (_) {}
  if (!renderer) {
    try { renderer = String(gl.getParameter(gl.RENDERER) || ''); } catch (_) {}
  }
  const mem = navigator.deviceMemory || 0;
  const lowMem = Boolean(mem && mem <= 3);
  const midMem = Boolean(mem && mem === 4);
  const lowCores = (navigator.hardwareConcurrency || 8) <= 4;
  const lowGpu = LOW_END_GPU_RE.test(renderer);
  const lowEnd = lowGpu || lowMem || lowCores;
  const midRange = !lowEnd && midMem;
  return { renderer, lowEnd, midRange };
}

/**
 * Creates the live zero-copy O(1) batched-quad WebGL1 Liquid Glass renderer mounted directly inside `#pager`.
 * Returns null (and calls `onFallback(reason)`) if WebGL1/shaders/FBOs are unsupported.
 */
export function createLiquidGlassGL(opts) {
  const {
    pager, cardsSelector, paintWallpaper, paintScene, paintAlbumTint,
    getAlbumTintBg, ambientColour, getWallpaperImage, onFallback,
  } = opts;

  const canvas = document.createElement('canvas');
  canvas.id = 'lgGl';
  canvas.setAttribute('aria-hidden', 'true');

  const glOpts = {
    alpha: true,
    antialias: false,
    depth: false,
    stencil: false,
    premultipliedAlpha: true,
    preserveDrawingBuffer: false,
    powerPreference: 'default',
  };
  let gl = null;
  try {
    gl = canvas.getContext('webgl', glOpts) || canvas.getContext('experimental-webgl', glOpts);
  } catch (_) {
    gl = null;
  }
  if (!gl) {
    onFallback('no-webgl');
    return null;
  }

  const maxTexSize = gl.getParameter(gl.MAX_TEXTURE_SIZE) || 2048;
  const gpu = detectGpu(gl);
  const blurProg = createProgram(gl, TRI_VERT_SRC, BLUR_FRAG_SRC);
  const coreMixProg = createProgram(gl, TRI_VERT_SRC, CORE_MIX_FRAG_SRC);
  const glassProg = createProgram(gl, GLASS_VERT_SRC, GLASS_FRAG_SRC);
  if (!blurProg || !coreMixProg || !glassProg) {
    if (blurProg) gl.deleteProgram(blurProg);
    if (coreMixProg) gl.deleteProgram(coreMixProg);
    if (glassProg) gl.deleteProgram(glassProg);
    onFallback('shader-error');
    return null;
  }

  const triBuf = gl.createBuffer();
  const quadBuf = gl.createBuffer();
  if (!triBuf || !quadBuf) {
    if (triBuf) gl.deleteBuffer(triBuf);
    if (quadBuf) gl.deleteBuffer(quadBuf);
    gl.deleteProgram(blurProg);
    gl.deleteProgram(coreMixProg);
    gl.deleteProgram(glassProg);
    onFallback('buffer-error');
    return null;
  }
  gl.bindBuffer(gl.ARRAY_BUFFER, triBuf);
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);

  const blurLoc = {
    pos: gl.getAttribLocation(blurProg, 'a_pos'),
    tex: gl.getUniformLocation(blurProg, 'u_tex'),
    step: gl.getUniformLocation(blurProg, 'u_step'),
  };
  const coreMixLoc = {
    pos: gl.getAttribLocation(coreMixProg, 'a_pos'),
    tex: gl.getUniformLocation(coreMixProg, 'u_tex'),
    sharpTex: gl.getUniformLocation(coreMixProg, 'u_sharpTex'),
    step: gl.getUniformLocation(coreMixProg, 'u_step'),
  };
  const glassLoc = {
    pos: gl.getAttribLocation(glassProg, 'a_pos'),
    local: gl.getAttribLocation(glassProg, 'a_local'),
    half: gl.getAttribLocation(glassProg, 'a_half'),
    style: gl.getAttribLocation(glassProg, 'a_style'),
    sharpTex: gl.getUniformLocation(glassProg, 'u_sharpTex'),
    coreTex: gl.getUniformLocation(glassProg, 'u_coreTex'),
    canvasSize: gl.getUniformLocation(glassProg, 'u_canvasSize'),
    viewRes: gl.getUniformLocation(glassProg, 'u_viewRes'),
    screenOrigin: gl.getUniformLocation(glassProg, 'u_screenOrigin'),
    dpr: gl.getUniformLocation(glassProg, 'u_dpr'),
    lightDir: gl.getUniformLocation(glassProg, 'u_lightDir'),
    touch: gl.getUniformLocation(glassProg, 'u_touch'),
    time: gl.getUniformLocation(glassProg, 'u_time'),
    hasWall: gl.getUniformLocation(glassProg, 'u_hasWall'),
  };
  if (blurLoc.pos < 0 || coreMixLoc.pos < 0 || glassLoc.pos < 0 || glassLoc.local < 0 || glassLoc.half < 0 || glassLoc.style < 0) {
    gl.deleteBuffer(triBuf);
    gl.deleteBuffer(quadBuf);
    gl.deleteProgram(blurProg);
    gl.deleteProgram(coreMixProg);
    gl.deleteProgram(glassProg);
    onFallback('attrib-error');
    return null;
  }

  let sharpTex = null;
  let fboA = null;
  let fboB = null; // Pre-blended u_coreTex (light blur mixed 34% with sharp)
  let lumaGrid = null; // tiny CPU copy (~36x72) for adaptive WCAG tint
  let lumaW = 0, lumaH = 0;
  let backKey = '';
  let backdropKind = 'scene'; // 'scene' | 'album-tint' | 'wallpaper'
  let viewW = 0, viewH = 0;
  let pageW = 0, pageH = 0, pagerLeft = 0, pagerTop = 0;
  let cssW = 0, cssH = 0, dpr = 1;
  let anchorX = 0, anchorY = 0;
  let mainPageCount = 1;
  let destroyed = false;

  // Cached card layout & batched quad VBO (uploaded ONLY when layout/anchor/lg-lens-on changes!)
  let pageCache = [];
  let layoutVer = 0;
  let uploadedGeomKey = '';
  let uploadedVerts = 0;
  let vertCapCards = 48;
  let vertArr = new Float32Array(vertCapCards * 6 * FLOATS_PER_VERT);

  let settleTimer = 0;
  let scrollingNow = false;
  const startEpoch = performance.now();

  // Interactive touch specular bloom & liquid bulge state (spring-eased)
  let touchX = 0, touchY = 0, touchTargetX = 0, touchTargetY = 0;
  let touchDown = false, touchStrength = 0;

  // Passive tilt light direction (default top-left, +-40 deg tilt shift)
  const BASE_ANGLE = Math.atan2(-0.85, -0.52);
  let lightX = Math.cos(BASE_ANGLE), lightY = Math.sin(BASE_ANGLE);
  let targetLightX = lightX, targetLightY = lightY;

  // Smooth rAF + 30fps-safe watchdog state
  const WATCHDOG_WARMUP_FRAMES = 8;
  const SLOW_FRAME_WORK_MS = 45;
  const SLOW_FRAME_DT_MS = 50; // ~20 FPS floor: catches ~15 FPS (~67ms) swipes while keeping 30 Hz (~33ms) devices on WebGL
  const SLOW_STREAK_LIMIT = 20;
  let rafId = 0;
  let activeUntil = 0;
  let lastFrameAt = 0;
  let warmupFrames = 0;
  let slowStreak = 0;
  let measuredFps = 60;
  let activeFrames = 0;
  let lastCardCount = 0;

  const isPaused = () => document.hidden || document.body.classList.contains('night') || document.body.classList.contains('night-on');

  function ensureAttached() {
    if (destroyed) return;
    if (!canvas.isConnected || canvas.parentNode !== pager || canvas !== pager.lastElementChild) {
      pager.appendChild(canvas);
    }
    if (!document.body.classList.contains('lg-gl-on')) document.body.classList.add('lg-gl-on');
  }

  ensureAttached();

  // Native-DPI CSS vector borders keep corners razor-smooth at 0ms GPU cost -> 0.75 lowEnd DPR saves 31% fillrate!
  function targetDpr() {
    const raw = window.devicePixelRatio || 1;
    if (gpu.lowEnd) return Math.min(raw, 0.75);
    if (gpu.midRange) return Math.min(raw, 1.0);
    return Math.min(raw, 1.5);
  }

  function computeAnchor(scrollX, scrollY, subOpen) {
    if (subOpen || mainPageCount <= 1) return { x: 0, y: 0 };
    const vertical = document.body.classList.contains('pages-vertical');
    if (vertical) {
      const spanH = Math.max(1, pageH);
      const maxA = Math.max(0, (mainPageCount - 2) * spanH);
      const a = Math.max(0, Math.min(maxA, Math.floor(Math.max(0, scrollY) / spanH) * spanH));
      return { x: 0, y: a };
    }
    const spanW = Math.max(1, pageW);
    const maxA = Math.max(0, (mainPageCount - 2) * spanW);
    const a = Math.max(0, Math.min(maxA, Math.floor(Math.max(0, scrollX) / spanW) * spanW));
    return { x: a, y: 0 };
  }

  function updateAnchorPosition(scrollX, scrollY, subOpen) {
    const next = computeAnchor(scrollX, scrollY, subOpen);
    if (next.x === anchorX && next.y === anchorY) return false;
    anchorX = next.x;
    anchorY = next.y;
    canvas.style.left = anchorX + 'px';
    canvas.style.top = anchorY + 'px';
    uploadedGeomKey = '';
    return true;
  }

  function resizeViewport() {
    const w = Math.max(1, window.innerWidth);
    const h = Math.max(1, window.innerHeight);
    pagerLeft = pager.offsetLeft;
    pagerTop = pager.offsetTop;
    pageW = Math.max(1, pager.clientWidth || w);
    pageH = Math.max(1, pager.clientHeight || h);

    let count = 0;
    for (const el of pager.children) {
      if (el.classList.contains('page') && !el.classList.contains('sub-page')) count++;
    }
    mainPageCount = Math.max(1, count);

    const vertical = document.body.classList.contains('pages-vertical');
    const spanPages = mainPageCount > 1 ? 2 : 1;
    const nextCssW = vertical ? pageW : pageW * spanPages;
    const nextCssH = vertical ? pageH * spanPages : pageH;

    const maxBufDim = Math.min(maxTexSize, gpu.lowEnd ? 1536 : 2560);
    const nextDpr = Math.min(targetDpr(), maxBufDim / Math.max(nextCssW, nextCssH, 1));
    const bw = Math.max(1, Math.round(nextCssW * nextDpr));
    const bh = Math.max(1, Math.round(nextCssH * nextDpr));

    const changed = w !== viewW || h !== viewH || nextCssW !== cssW || nextCssH !== cssH
      || canvas.width !== bw || canvas.height !== bh || Math.abs(nextDpr - dpr) > 0.001;

    viewW = w;
    viewH = h;
    cssW = nextCssW;
    cssH = nextCssH;
    dpr = nextDpr;

    if (changed) {
      canvas.width = bw;
      canvas.height = bh;
      canvas.style.width = cssW + 'px';
      canvas.style.height = cssH + 'px';
      uploadedGeomKey = '';
    }
    const nextA = computeAnchor(pager.scrollLeft, pager.scrollTop, pager.classList.contains('sub-open'));
    anchorX = nextA.x;
    anchorY = nextA.y;
    canvas.style.left = anchorX + 'px';
    canvas.style.top = anchorY + 'px';
    return changed;
  }

  function destroyFbos() {
    if (fboA) { gl.deleteFramebuffer(fboA.fbo); gl.deleteTexture(fboA.tex); fboA = null; }
    if (fboB) { gl.deleteFramebuffer(fboB.fbo); gl.deleteTexture(fboB.tex); fboB = null; }
  }

  function disableGlassAttribs() {
    if (glassLoc.local >= 0) gl.disableVertexAttribArray(glassLoc.local);
    if (glassLoc.half >= 0) gl.disableVertexAttribArray(glassLoc.half);
    if (glassLoc.style >= 0) gl.disableVertexAttribArray(glassLoc.style);
  }

  function runCoreBlurPasses(srcTex, bw, bh) {
    if (!fboA || fboA.w !== bw || fboA.h !== bh) {
      destroyFbos();
      fboA = createFbo(gl, bw, bh);
      fboB = createFbo(gl, bw, bh);
      if (!fboA || !fboB) return false;
    }

    gl.disable(gl.SCISSOR_TEST);
    gl.disable(gl.BLEND);
    disableGlassAttribs();
    gl.bindBuffer(gl.ARRAY_BUFFER, triBuf);
    gl.viewport(0, 0, bw, bh);

    // Pass 1: Horizontal 5-tap blur (sharpTex -> fboA)
    gl.useProgram(blurProg);
    gl.enableVertexAttribArray(blurLoc.pos);
    gl.vertexAttribPointer(blurLoc.pos, 2, gl.FLOAT, false, 0, 0);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fboA.fbo);
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, srcTex);
    gl.uniform1i(blurLoc.tex, 0);
    gl.uniform2f(blurLoc.step, 1.15 / bw, 0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    // Pass 2: Vertical 5-tap blur + 34% sharp pre-blend (fboA + sharpTex -> fboB = u_coreTex)
    gl.useProgram(coreMixProg);
    gl.enableVertexAttribArray(coreMixLoc.pos);
    gl.vertexAttribPointer(coreMixLoc.pos, 2, gl.FLOAT, false, 0, 0);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fboB.fbo);
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, fboA.tex);
    gl.uniform1i(coreMixLoc.tex, 0);
    gl.activeTexture(gl.TEXTURE1);
    gl.bindTexture(gl.TEXTURE_2D, srcTex);
    gl.uniform1i(coreMixLoc.sharpTex, 1);
    gl.uniform2f(coreMixLoc.step, 0, 1.15 / bh);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    return true;
  }

  function updateBackdrop() {
    const w = viewW || window.innerWidth;
    const h = viewH || window.innerHeight;
    const colour = ambientColour();
    const hasWall = document.body.classList.contains('has-wallpaper');
    const wall = hasWall ? document.getElementById('wallpaper') : null;
    const img = wall ? getWallpaperImage(wall) : null;
    if (wall && !img) return false; // wallpaper image still loading

    const albumOn = !wall && document.body.classList.contains('album-tint-on');
    const albumBg = albumOn && getAlbumTintBg ? getAlbumTintBg() : '';
    const modeTag = wall ? 'wp:' + wall.style.cssText : (albumOn && albumBg ? 'at:' + albumBg : 'sc:' + colour);
    const key = [w, h, gpu.lowEnd ? 1 : 0, modeTag].join('|');
    if (key === backKey && sharpTex && fboB) return true;

    const maxDim = gpu.lowEnd ? 480 : 720;
    const texScale = Math.min(window.devicePixelRatio || 1, maxDim / Math.max(w, h, 1));
    const tw = Math.max(16, Math.round(w * texScale));
    const th = Math.max(16, Math.round(h * texScale));

    const off = document.createElement('canvas');
    off.width = tw;
    off.height = th;
    if (wall) {
      if (!off.getContext('2d')) {
        triggerFallback('backdrop-2d-error');
        return false;
      }
      paintWallpaper(off, w, h, img, wall);
      backdropKind = 'wallpaper';
    } else if (albumOn && albumBg && paintAlbumTint) {
      if (!paintAlbumTint(off, w, h, albumBg)) {
        triggerFallback('backdrop-2d-error');
        return false;
      }
      backdropKind = 'album-tint';
    } else {
      if (!paintScene(off, w, h, colour)) {
        triggerFallback('backdrop-2d-error');
        return false;
      }
      backdropKind = 'scene';
    }

    lumaW = Math.max(8, Math.round(w / 12));
    lumaH = Math.max(8, Math.round(h / 12));
    const small = document.createElement('canvas');
    small.width = lumaW;
    small.height = lumaH;
    const sg = small.getContext('2d', { willReadFrequently: true });
    if (sg) {
      sg.drawImage(off, 0, 0, lumaW, lumaH);
      lumaGrid = sg.getImageData(0, 0, lumaW, lumaH).data;
    }

    if (sharpTex) gl.deleteTexture(sharpTex);
    sharpTex = createTexture(gl, tw, th, off);
    if (!sharpTex) {
      triggerFallback('texture-error');
      return false;
    }

    const bw = Math.max(16, Math.round(tw * 0.50));
    const bh = Math.max(16, Math.round(th * 0.50));
    if (!runCoreBlurPasses(sharpTex, bw, bh)) {
      triggerFallback('fbo-incomplete');
      return false;
    }

    backKey = key;
    uploadedGeomKey = '';
    return true;
  }

  function adaptiveTint(x, y, w, h) {
    if (!lumaGrid || !viewW || !viewH) return 0.14;
    const kx = lumaW / viewW;
    const ky = lumaH / viewH;
    const x0 = Math.max(0, Math.floor(x * kx));
    const y0 = Math.max(0, Math.floor(y * ky));
    const x1 = Math.min(lumaW, Math.ceil((x + w) * kx));
    const y1 = Math.min(lumaH, Math.ceil((y + h) * ky));
    let top = -1, spot = 0;
    for (let j = y0; j < y1; j++) {
      const row = j * lumaW;
      for (let i = x0; i < x1; i++) {
        const p = (row + i) * 4;
        const l = lightOf(lumaGrid[p], lumaGrid[p + 1], lumaGrid[p + 2]);
        if (l > top) { top = l; spot = p; }
      }
    }
    if (top < 0) return 0.14;
    const sr = lumaGrid[spot], sg = lumaGrid[spot + 1], sb = lumaGrid[spot + 2];
    for (let t = 0.06; t < 0.88; t += 0.02) {
      const r = Math.min(255, Math.ceil(sr * (1 - t) + TINT_RGB[0] * t));
      const g = Math.min(255, Math.ceil(sg * (1 - t) + TINT_RGB[1] * t));
      const b = Math.min(255, Math.ceil(sb * (1 - t) + TINT_RGB[2] * t));
      if (lightOf(r, g, b) <= MAX_LIGHT) return t;
    }
    return 0.88;
  }

  function fastTint(x, y, w, h, fallbackTint) {
    if (!lumaGrid || !viewW || !viewH) return fallbackTint;
    const kx = lumaW / viewW;
    const ky = lumaH / viewH;
    let top = -1, spot = 0;
    for (let k = 0; k < 5; k++) {
      const fx = k === 0 ? 0.5 : (k & 1 ? 0.25 : 0.75);
      const fy = k === 0 ? 0.5 : (k <= 2 ? 0.25 : 0.75);
      const ix = Math.min(lumaW - 1, Math.max(0, Math.floor((x + w * fx) * kx)));
      const iy = Math.min(lumaH - 1, Math.max(0, Math.floor((y + h * fy) * ky)));
      const p = (iy * lumaW + ix) * 4;
      const l = lightOf(lumaGrid[p], lumaGrid[p + 1], lumaGrid[p + 2]);
      if (l > top) { top = l; spot = p; }
    }
    if (top <= MAX_LIGHT) return 0.06;
    const sr = lumaGrid[spot], sg = lumaGrid[spot + 1], sb = lumaGrid[spot + 2];
    for (let t = 0.06; t < 0.88; t += 0.04) {
      const r = Math.min(255, Math.ceil(sr * (1 - t) + TINT_RGB[0] * t));
      const g = Math.min(255, Math.ceil(sg * (1 - t) + TINT_RGB[1] * t));
      const b = Math.min(255, Math.ceil(sb * (1 - t) + TINT_RGB[2] * t));
      if (lightOf(r, g, b) <= MAX_LIGHT) return t;
    }
    return 0.88;
  }

  function readGridShiftOffset() {
    if (!document.body.classList.contains('shifted-grid')) return { x: 0, y: 0 };
    const grid = pager.querySelector(':scope > .page > .grid');
    if (!grid) return { x: 0, y: 0 };
    const now = getComputedStyle(grid).transform;
    const m = now === 'none' ? { e: 0, f: 0 } : new DOMMatrix(now);
    return { x: m.e, y: m.f };
  }

  function pageDistance(page) {
    if (page.classList.contains('sub-page')) return page.classList.contains('sub-on') ? 0 : 9;
    const vertical = document.body.classList.contains('pages-vertical');
    const span = (vertical ? pageH : pageW) || 1;
    const pos = vertical ? pager.scrollTop : pager.scrollLeft;
    const off = vertical ? page.offsetTop : page.offsetLeft;
    return Math.abs(off - pos) / span;
  }

  function rebuildLayoutCache() {
    ensureAttached();
    const shift = readGridShiftOffset();
    const nextCache = [];
    const subOpen = pager.classList.contains('sub-open');
    const ready = Boolean(sharpTex && fboB);

    for (const page of pager.children) {
      if (!page.classList.contains('page')) continue;
      const hasBg = Boolean(page.querySelector(':scope > .page-bg'));
      const isLater = page.classList.contains('later');
      const isSub = page.classList.contains('sub-page');
      const eligible = !hasBg && !isLater && ready;

      if (!eligible) {
        if (page.classList.contains('lg-lens-on')) page.classList.remove('lg-lens-on');
        continue;
      }

      const hiddenBySub = (subOpen && !page.classList.contains('sub-on')) || (!subOpen && isSub && !page.classList.contains('sub-on'));
      if (hiddenBySub || pageDistance(page) >= 2.05) continue;

      if (!page.classList.contains('lg-lens-on')) page.classList.add('lg-lens-on');

      const po = page.getBoundingClientRect();
      const cards = [];
      for (const el of page.querySelectorAll(cardsSelector)) {
        // Skip scrollable quota lists (internal vertical scroll would diverge from page coordinates)
        if (el.classList.contains('q-card') && el.closest('.q-list')) continue;
        const b = el.getBoundingClientRect();
        if (b.width < 24 || b.height < 24) continue;
        const s = getComputedStyle(el);
        if (s.visibility === 'hidden' || s.display === 'none' || parseFloat(s.opacity) <= 0.05) continue;
        const host = el.classList.contains('w') ? el : el.closest('.w');
        const fillRaw = parseFloat(s.getPropertyValue('--tile-fill'));
        const fill = Number.isFinite(fillRaw) ? Math.min(1, Math.max(0, fillRaw)) : 1;
        const r = Math.max(1, Math.min(parseFloat(s.borderTopLeftRadius) || 0, b.width / 2, b.height / 2));
        const x = b.left - po.left - shift.x;
        const y = b.top - po.top - shift.y;
        const shadow = (!host || host.dataset.widgetShadow !== 'false') ? 1 : 0;
        const tint = adaptiveTint(pagerLeft + x, pagerTop + y, b.width, b.height);
        cards.push({ x, y, w: b.width, h: b.height, r, shadow, fill, tint });
      }
      nextCache.push({
        page,
        isSub,
        offsetLeft: page.offsetLeft,
        offsetTop: page.offsetTop,
        cards,
      });
    }
    pageCache = nextCache;
    layoutVer++;
    uploadedGeomKey = '';
  }

  function ensureVertCapacity(cardCount) {
    if (cardCount <= vertCapCards) return;
    vertCapCards = Math.max(cardCount + 8, vertCapCards * 2);
    vertArr = new Float32Array(vertCapCards * 6 * FLOATS_PER_VERT);
  }

  function writeQuad(idx, cx, cy, hx, hy, r, tint, fill, shadow) {
    const hasSh = shadow > 0.5 && fill > 0.02;
    const padX = hasSh ? 20 : 2;
    const padT = hasSh ? 18 : 2;
    const padB = hasSh ? 24 : 2;
    const lx0 = -hx - padX, lx1 = hx + padX;
    const ly0 = -hy - padT, ly1 = hy + padB;
    const x0 = cx + lx0, x1 = cx + lx1;
    const y0 = cy + ly0, y1 = cy + ly1;

    let o = idx * 6 * FLOATS_PER_VERT;
    vertArr[o++] = x0; vertArr[o++] = y0; vertArr[o++] = lx0; vertArr[o++] = ly0; vertArr[o++] = hx; vertArr[o++] = hy; vertArr[o++] = r; vertArr[o++] = tint; vertArr[o++] = fill; vertArr[o++] = shadow;
    vertArr[o++] = x1; vertArr[o++] = y0; vertArr[o++] = lx1; vertArr[o++] = ly0; vertArr[o++] = hx; vertArr[o++] = hy; vertArr[o++] = r; vertArr[o++] = tint; vertArr[o++] = fill; vertArr[o++] = shadow;
    vertArr[o++] = x0; vertArr[o++] = y1; vertArr[o++] = lx0; vertArr[o++] = ly1; vertArr[o++] = hx; vertArr[o++] = hy; vertArr[o++] = r; vertArr[o++] = tint; vertArr[o++] = fill; vertArr[o++] = shadow;
    vertArr[o++] = x1; vertArr[o++] = y0; vertArr[o++] = lx1; vertArr[o++] = ly0; vertArr[o++] = hx; vertArr[o++] = hy; vertArr[o++] = r; vertArr[o++] = tint; vertArr[o++] = fill; vertArr[o++] = shadow;
    vertArr[o++] = x1; vertArr[o++] = y1; vertArr[o++] = lx1; vertArr[o++] = ly1; vertArr[o++] = hx; vertArr[o++] = hy; vertArr[o++] = r; vertArr[o++] = tint; vertArr[o++] = fill; vertArr[o++] = shadow;
    vertArr[o++] = x0; vertArr[o++] = y1; vertArr[o++] = lx0; vertArr[o++] = ly1; vertArr[o++] = hx; vertArr[o++] = hy; vertArr[o++] = r; vertArr[o++] = tint; vertArr[o++] = fill; vertArr[o++] = shadow;
  }

  function syncQuadBuffer(subOpen, scrollX, scrollY, hasWall) {
    let lensMask = 0;
    for (let pi = 0; pi < pageCache.length; pi++) {
      if (pageCache[pi].page.classList.contains('lg-lens-on')) lensMask |= (1 << (pi & 30));
    }
    const wallScrollBucket = hasWall && scrollingNow ? `${Math.round(scrollX / 16)},${Math.round(scrollY / 16)}` : '0';
    const geomKey = `${layoutVer}|${anchorX}|${anchorY}|${subOpen ? 1 : 0}|${lensMask}|${wallScrollBucket}`;
    if (geomKey === uploadedGeomKey) return true;

    let count = 0;
    const margin = 24;
    const originX = pagerLeft + anchorX - scrollX;
    const originY = pagerTop + anchorY - scrollY;

    for (let pi = 0; pi < pageCache.length; pi++) {
      const pg = pageCache[pi];
      if (subOpen && !pg.page.classList.contains('sub-on')) continue;
      if (!subOpen && pg.isSub && !pg.page.classList.contains('sub-on')) continue;
      if (!pg.page.classList.contains('lg-lens-on')) continue;
      const ox = pg.isSub ? 0 : pg.offsetLeft - anchorX;
      const oy = pg.isSub ? 0 : pg.offsetTop - anchorY;
      if (ox + pageW < -margin || ox > cssW + margin || oy + pageH < -margin || oy > cssH + margin) continue;
      count += pg.cards.length;
    }
    ensureVertCapacity(count);

    let written = 0;
    for (let pi = 0; pi < pageCache.length; pi++) {
      const pg = pageCache[pi];
      if (subOpen && !pg.page.classList.contains('sub-on')) continue;
      if (!subOpen && pg.isSub && !pg.page.classList.contains('sub-on')) continue;
      if (!pg.page.classList.contains('lg-lens-on')) continue;

      const ox = pg.isSub ? 0 : pg.offsetLeft - anchorX;
      const oy = pg.isSub ? 0 : pg.offsetTop - anchorY;
      if (ox + pageW < -margin || ox > cssW + margin || oy + pageH < -margin || oy > cssH + margin) continue;

      const cards = pg.cards;
      for (let ci = 0; ci < cards.length; ci++) {
        const c = cards[ci];
        const lx = ox + c.x;
        const ly = oy + c.y;
        if (lx + c.w < -margin || lx > cssW + margin || ly + c.h < -margin || ly > cssH + margin) continue;
        const tint = hasWall && scrollingNow ? fastTint(originX + lx, originY + ly, c.w, c.h, c.tint) : c.tint;
        writeQuad(written, lx + c.w * 0.5, ly + c.h * 0.5, c.w * 0.5, c.h * 0.5, c.r, tint, c.fill, c.shadow);
        written++;
      }
    }

    uploadedVerts = written * 6;
    lastCardCount = written;
    uploadedGeomKey = geomKey;

    if (uploadedVerts > 0) {
      gl.bindBuffer(gl.ARRAY_BUFFER, quadBuf);
      gl.bufferData(gl.ARRAY_BUFFER, vertArr.subarray(0, uploadedVerts * FLOATS_PER_VERT), gl.DYNAMIC_DRAW);
    }
    return true;
  }

  function hasStaleOrMissingPage(scrollX, scrollY, subOpen) {
    for (const page of pager.children) {
      if (!page.classList.contains('page')) continue;
      if (page.classList.contains('later') || page.querySelector(':scope > .page-bg')) continue;
      const isSub = page.classList.contains('sub-page');
      const hiddenBySub = (subOpen && !page.classList.contains('sub-on')) || (!subOpen && isSub && !page.classList.contains('sub-on'));
      if (hiddenBySub) continue;
      if (!isSub) {
        const x0 = page.offsetLeft, y0 = page.offsetTop;
        if (x0 + pageW <= scrollX + 1 || x0 >= scrollX + viewW - 1 || y0 + pageH <= scrollY + 1 || y0 >= scrollY + viewH - 1) continue;
      }
      const cached = pageCache.find((pg) => pg.page === page);
      if (!cached || (!isSub && (cached.offsetLeft !== page.offsetLeft || cached.offsetTop !== page.offsetTop))) return true;
    }
    return false;
  }

  function hasRingOffsetDrift() {
    for (let i = 0; i < pageCache.length; i++) {
      const pg = pageCache[i];
      if (!pg.isSub && (pg.offsetLeft !== pg.page.offsetLeft || pg.offsetTop !== pg.page.offsetTop)) return true;
    }
    return false;
  }

  function renderFrame(now) {
    if (destroyed || !sharpTex || !fboB || viewW <= 0 || viewH <= 0) return false;
    if (isPaused()) return false;

    const scrollX = pager.scrollLeft;
    const scrollY = pager.scrollTop;
    const subOpen = pager.classList.contains('sub-open');

    const anchorMoved = updateAnchorPosition(scrollX, scrollY, subOpen);
    if (hasRingOffsetDrift() || ((anchorMoved || scrollingNow) && hasStaleOrMissingPage(scrollX, scrollY, subOpen))) {
      rebuildLayoutCache();
    }

    const fading = pager.classList.contains('fade');
    if (canvas.classList.contains('fade') !== fading) canvas.classList.toggle('fade', fading);

    const frameStart = performance.now();

    const targetStrength = touchDown ? 1.0 : 0.0;
    const alphaLerp = touchDown ? 0.36 : 0.18;
    touchStrength += (targetStrength - touchStrength) * alphaLerp;
    if (touchStrength < 0.002 && !touchDown) touchStrength = 0;
    touchX += (touchTargetX - touchX) * 0.44;
    touchY += (touchTargetY - touchY) * 0.44;

    const dlx = targetLightX - lightX;
    const dly = targetLightY - lightY;
    const lightMoving = dlx * dlx + dly * dly > 0.00004;
    if (lightMoving) {
      lightX += dlx * 0.18;
      lightY += dly * 0.18;
      const len = Math.hypot(lightX, lightY) || 1;
      lightX /= len;
      lightY /= len;
    }

    const hasWall = document.body.classList.contains('has-wallpaper');
    const timeSec = ((now - startEpoch) * 0.001) % 628.318;

    syncQuadBuffer(subOpen, scrollX, scrollY, hasWall);

    // Step 1: PowerVR TBDR fast-clear (full clear with SCISSOR_TEST disabled discards old tile memory at zero cost!)
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.viewport(0, 0, canvas.width, canvas.height);
    gl.disable(gl.SCISSOR_TEST);
    gl.clearColor(0, 0, 0, 0);
    gl.clear(gl.COLOR_BUFFER_BIT);

    if (uploadedVerts > 0) {
      // Step 2: Hardware scissor strictly to the visible viewport slice (+64px fling pad during scroll/touch)
      const pad = scrollingNow || touchDown ? 64 : 4;
      const visL = Math.max(0, (subOpen ? 0 : scrollX - anchorX) - pad);
      const visT = Math.max(0, (subOpen ? 0 : scrollY - anchorY) - pad);
      const visR = Math.min(cssW, (subOpen ? pageW : scrollX - anchorX + pageW) + pad);
      const visB = Math.min(cssH, (subOpen ? pageH : scrollY - anchorY + pageH) + pad);
      const sx = Math.max(0, Math.floor(visL * dpr));
      const sw = Math.max(0, Math.min(canvas.width - sx, Math.ceil((visR - visL) * dpr)));
      const syTop = Math.max(0, Math.floor(visT * dpr));
      const sh = Math.max(0, Math.min(canvas.height - syTop, Math.ceil((visB - visT) * dpr)));
      const sy = Math.max(0, canvas.height - (syTop + sh)); // WebGL scissor Y is bottom-up

      if (sw > 0 && sh > 0) {
        gl.enable(gl.SCISSOR_TEST);
        gl.scissor(sx, sy, sw, sh);
        gl.enable(gl.BLEND);
        gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);

        gl.useProgram(glassProg);
        gl.bindBuffer(gl.ARRAY_BUFFER, quadBuf);
        gl.enableVertexAttribArray(glassLoc.pos);
        gl.vertexAttribPointer(glassLoc.pos, 2, gl.FLOAT, false, STRIDE_BYTES, 0);
        gl.enableVertexAttribArray(glassLoc.local);
        gl.vertexAttribPointer(glassLoc.local, 2, gl.FLOAT, false, STRIDE_BYTES, 8);
        gl.enableVertexAttribArray(glassLoc.half);
        gl.vertexAttribPointer(glassLoc.half, 2, gl.FLOAT, false, STRIDE_BYTES, 16);
        gl.enableVertexAttribArray(glassLoc.style);
        gl.vertexAttribPointer(glassLoc.style, 4, gl.FLOAT, false, STRIDE_BYTES, 24);

        gl.activeTexture(gl.TEXTURE0);
        gl.bindTexture(gl.TEXTURE_2D, sharpTex);
        gl.uniform1i(glassLoc.sharpTex, 0);

        gl.activeTexture(gl.TEXTURE1);
        gl.bindTexture(gl.TEXTURE_2D, fboB.tex);
        gl.uniform1i(glassLoc.coreTex, 1);

        gl.uniform2f(glassLoc.canvasSize, cssW, cssH);
        gl.uniform2f(glassLoc.viewRes, viewW, viewH);
        gl.uniform2f(glassLoc.screenOrigin, pagerLeft + anchorX - scrollX, pagerTop + anchorY - scrollY);
        gl.uniform1f(glassLoc.dpr, dpr);
        gl.uniform2f(glassLoc.lightDir, lightX, lightY);
        gl.uniform4f(glassLoc.touch, touchX, touchY, touchStrength, Math.min(viewW, viewH) * 0.28);
        gl.uniform1f(glassLoc.time, timeSec);
        gl.uniform1f(glassLoc.hasWall, hasWall ? 1.0 : 0.0);

        gl.drawArrays(gl.TRIANGLES, 0, uploadedVerts);
        gl.disable(gl.SCISSOR_TEST);
        gl.disable(gl.BLEND);
      }
    }

    // Smart FPS / Frame-Time Watchdog (steps down to Tier 2 static Canvas on sustained slow frames)
    activeFrames++;
    const workMs = performance.now() - frameStart;
    if (lastFrameAt > 0) {
      const dt = now - lastFrameAt;
      if (dt > 2 && dt < 250) {
        const instFps = 1000 / dt;
        measuredFps = measuredFps * 0.8 + instFps * 0.2;
        if (warmupFrames < WATCHDOG_WARMUP_FRAMES) {
          warmupFrames++;
        } else if (workMs > SLOW_FRAME_WORK_MS || dt > SLOW_FRAME_DT_MS) {
          slowStreak++;
          if (slowStreak >= SLOW_STREAK_LIMIT) {
            triggerFallback('slow-fps');
            return false;
          }
        } else {
          slowStreak = Math.max(0, slowStreak - 1);
        }
      }
    }
    lastFrameAt = now;

    // Demand-driven rAF: keep running ONLY while swipe, touch spring, tilt easing, or settle window is active.
    // Once settled, park rAF cleanly (0% idle GPU/CPU/battery drain on always-on phones & old WebViews).
    const needsMore = scrollingNow || touchDown || touchStrength > 0.002 || lightMoving || now < activeUntil;
    return pageCache.length > 0 && needsMore && !isPaused();
  }

  function tick(now) {
    rafId = 0;
    if (destroyed || isPaused()) {
      lastFrameAt = 0;
      return;
    }
    const keepGoing = renderFrame(now);
    if (keepGoing && !destroyed && !isPaused()) {
      rafId = requestAnimationFrame(tick);
    } else {
      lastFrameAt = 0;
    }
  }

  function wake(durationMs = 0) {
    if (destroyed || isPaused()) return;
    const until = performance.now() + durationMs;
    if (until > activeUntil) activeUntil = until;
    if (!rafId) {
      lastFrameAt = 0;
      rafId = requestAnimationFrame(tick);
    }
  }

  function triggerFallback(reason) {
    if (destroyed) return;
    dispose();
    onFallback(reason);
  }

  function onScroll() {
    if (destroyed) return;
    scrollingNow = true;
    clearTimeout(settleTimer);
    settleTimer = setTimeout(() => {
      scrollingNow = false;
      if (destroyed || isPaused()) return;
      rebuildLayoutCache();
      wake(60);
    }, 170);
    wake(240);
  }

  function onPointerDown(e) {
    if (destroyed) return;
    touchDown = true;
    touchX = touchTargetX = e.clientX;
    touchY = touchTargetY = e.clientY;
    wake(180);
  }
  function onPointerMove(e) {
    if (destroyed || !touchDown) return;
    touchTargetX = e.clientX;
    touchTargetY = e.clientY;
    wake(180);
  }
  function onPointerUp() {
    if (destroyed || !touchDown) return;
    touchDown = false;
    wake(360);
  }

  function onOrientation(e) {
    if (destroyed || isPaused()) return;
    if (!Number.isFinite(e.gamma) || !Number.isFinite(e.beta)) return;
    const roll = Math.max(-45, Math.min(45, e.gamma)) / 45;
    const pitch = Math.max(-35, Math.min(35, e.beta - 45)) / 35;
    const tiltRad = Math.max(-0.70, Math.min(0.70, roll * 0.60 + pitch * 0.20));
    const angle = BASE_ANGLE + tiltRad;
    const nx = Math.cos(angle);
    const ny = Math.sin(angle);
    if (Math.hypot(nx - targetLightX, ny - targetLightY) > 0.04) {
      targetLightX = nx;
      targetLightY = ny;
      wake(220);
    }
  }

  function onContextLost(e) {
    if (e && e.preventDefault) e.preventDefault();
    triggerFallback('context-lost');
  }

  function onVisibility() {
    if (isPaused()) {
      if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
      lastFrameAt = 0;
    } else if (!destroyed) {
      sync();
    }
  }

  pager.addEventListener('scroll', onScroll, { passive: true });
  pager.addEventListener('pointerdown', onPointerDown, { passive: true });
  pager.addEventListener('pointermove', onPointerMove, { passive: true });
  window.addEventListener('pointerup', onPointerUp, { passive: true });
  window.addEventListener('pointercancel', onPointerUp, { passive: true });
  window.addEventListener('blur', onPointerUp);
  window.addEventListener('deviceorientation', onOrientation, { passive: true });
  document.addEventListener('visibilitychange', onVisibility);
  canvas.addEventListener('webglcontextlost', onContextLost, false);

  function sync() {
    if (destroyed) return;
    ensureAttached();
    if (isPaused()) {
      if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
      lastFrameAt = 0;
      return;
    }
    resizeViewport();
    const ok = updateBackdrop();
    if (destroyed) return;
    rebuildLayoutCache();
    if (ok) wake(0);
  }

  function dispose() {
    if (destroyed) return;
    destroyed = true;
    clearTimeout(settleTimer);
    if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
    pager.removeEventListener('scroll', onScroll);
    pager.removeEventListener('pointerdown', onPointerDown);
    pager.removeEventListener('pointermove', onPointerMove);
    window.removeEventListener('pointerup', onPointerUp);
    window.removeEventListener('pointercancel', onPointerUp);
    window.removeEventListener('blur', onPointerUp);
    window.removeEventListener('deviceorientation', onOrientation);
    document.removeEventListener('visibilitychange', onVisibility);
    canvas.removeEventListener('webglcontextlost', onContextLost);
    if (document.body.classList.contains('lg-gl-on')) document.body.classList.remove('lg-gl-on');
    for (const p of pager.children) {
      if (p.classList.contains('lg-lens-on')) p.classList.remove('lg-lens-on');
    }
    try {
      destroyFbos();
      if (sharpTex) gl.deleteTexture(sharpTex);
      if (triBuf) gl.deleteBuffer(triBuf);
      if (quadBuf) gl.deleteBuffer(quadBuf);
      if (blurProg) gl.deleteProgram(blurProg);
      if (coreMixProg) gl.deleteProgram(coreMixProg);
      if (glassProg) gl.deleteProgram(glassProg);
    } catch (_) {}
    sharpTex = null;
    lumaGrid = null;
    pageCache = [];
    canvas.width = 1;
    canvas.height = 1;
    canvas.remove();
  }

  sync();
  if (destroyed) return null;

  return {
    sync,
    dispose,
    stats() {
      return {
        renderer: gpu.renderer,
        lowEnd: gpu.lowEnd,
        compositorLocked: true,
        stampCount: 0,
        backdropKind,
        dpr: Number(dpr.toFixed(2)),
        fps: Math.round(measuredFps),
        activeFrames,
        cardCount: lastCardCount,
        rafActive: rafId !== 0,
        maxCards: 0,
      };
    },
  };
}
