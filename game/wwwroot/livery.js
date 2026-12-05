'use strict';
// Racing liveries: sponsor logos, numbers, team and car names and the paint scheme of every stock car are painted
// into one 512 x 512 texture per car. Each triangle of the 3D body is mapped onto that texture by projecting it
// from the side, from above, from the front or from behind (in the car's own undamaged frame), so the decals sit on
// the real panels, bend with them in a crash and come off with them. All sponsors are made up.

const Livery = (() => {
  const SIZE = 512;
  // texture regions, in pixels: left side, right side, top (hood, roof, deck lid), nose, tail
  const R = { sl: [0, 0, 512, 112], sr: [0, 112, 512, 112], top: [0, 224, 512, 192], fr: [0, 416, 256, 96], rr: [256, 416, 256, 96] };

  // ---------------------------------------------------------------- sponsors (fictional)
  // shape: how the logo is built; bg / fg / ac: background, lettering, accent; tag: the line under the name
  const SPONSORS = {
    VOLTA: { tag: 'ENERGY DRINK', shape: 'bolt', bg: '#111214', fg: '#c6ff1a', ac: '#ffffff' },
    COASTAL: { tag: 'INSURANCE', shape: 'wave', bg: '#0b4fa8', fg: '#ffffff', ac: '#5ad1ff' },
    TUNDRA: { tag: 'ALL-SEASON TIRES', shape: 'mountain', bg: '#ffffff', fg: '#111111', ac: '#e8711a' },
    SUNWAVE: { tag: 'AIRLINES', shape: 'sun', bg: '#ffb21a', fg: '#3a1460', ac: '#ff5a1a' },
    HARVEST: { tag: 'FARM FRESH FOODS', shape: 'leaf', bg: '#f4f0dc', fg: '#1f6b2a', ac: '#e3a21a' },
    POLAR: { tag: 'COLA', shape: 'oval', bg: '#d8f2ff', fg: '#0a3d7a', ac: '#e0222a' },
    GALE: { tag: 'MOTOR OIL', shape: 'slant', bg: '#1a1a1a', fg: '#ffd21a', ac: '#e0222a' },
    STARLINE: { tag: 'WIRELESS', shape: 'star', bg: '#ffffff', fg: '#b3121a', ac: '#0b2f78' },
    ONYX: { tag: 'POWER TOOLS', shape: 'box', bg: '#111111', fg: '#ffffff', ac: '#f2c21a' },
    BLAZE: { tag: 'HOT SAUCE', shape: 'flame', bg: '#ffffff', fg: '#d0161a', ac: '#ff9a1a' },
    LUNAR: { tag: 'SAVINGS BANK', shape: 'moon', bg: '#0d1a3a', fg: '#e8ecf5', ac: '#9fb7ff' },
    GOLDEN: { tag: 'GRAIN CEREAL', shape: 'oval', bg: '#ffcf33', fg: '#6a3410', ac: '#ffffff' },
    ATLAS: { tag: 'FREIGHT', shape: 'globe', bg: '#ffffff', fg: '#0a3a7a', ac: '#e0222a' },
    NOVA: { tag: 'ELECTRONICS', shape: 'star', bg: '#22104a', fg: '#ffffff', ac: '#ff4fd8' },
    RIDGE: { tag: 'OUTDOOR GEAR', shape: 'mountain', bg: '#2d4a1e', fg: '#ffffff', ac: '#f2b31a' },
    COMET: { tag: 'PIZZA', shape: 'slant', bg: '#e0222a', fg: '#ffffff', ac: '#ffd21a' },
    SUMMIT: { tag: 'BUILDERS', shape: 'mountain', bg: '#f2b31a', fg: '#1a1a1a', ac: '#ffffff' },
    HARBOR: { tag: 'LOGISTICS', shape: 'wave', bg: '#ffffff', fg: '#0d3b66', ac: '#2a9df4' },
    BOLT: { tag: 'BATTERIES', shape: 'bolt', bg: '#ff7a00', fg: '#111111', ac: '#ffffff' },
    CANYON: { tag: 'COFFEE ROASTERS', shape: 'sun', bg: '#5a2e14', fg: '#ffe0b0', ac: '#e8711a' },
    ORBIT: { tag: 'SATELLITE TV', shape: 'globe', bg: '#0b1f3a', fg: '#ffffff', ac: '#38e1ff' },
    PIONEER: { tag: 'SEED CO.', shape: 'leaf', bg: '#ffd21a', fg: '#1f4d1a', ac: '#1f4d1a' },
    GLACIER: { tag: 'SPRING WATER', shape: 'mountain', bg: '#e8f8ff', fg: '#0a5fa8', ac: '#7fd3ff' },
    EMBER: { tag: 'BBQ GRILLS', shape: 'flame', bg: '#1a1a1a', fg: '#ff6a1a', ac: '#ffd21a' },
    RIPTIDE: { tag: 'SURF WEAR', shape: 'wave', bg: '#00a6a6', fg: '#ffffff', ac: '#0b2f4a' },
    TRAXION: { tag: 'PERFORMANCE', shape: 'slant', bg: '#ffffff', fg: '#111111', ac: '#e0222a' },
    QUICKSTOP: { tag: 'TRAVEL CENTERS', shape: 'box', bg: '#e0222a', fg: '#ffffff', ac: '#ffd21a' },
    REDHAWK: { tag: 'SECURITY', shape: 'shield', bg: '#111111', fg: '#ff3a2a', ac: '#ffffff' },
    MAXGRIP: { tag: 'BRAKE PADS', shape: 'slant', bg: '#ffd21a', fg: '#111111', ac: '#111111' },
    FUELCORE: { tag: 'RACE FUEL', shape: 'flame', bg: '#0b3a7a', fg: '#ffffff', ac: '#ff9a1a' },
    IRONCLAD: { tag: 'WORK BOOTS', shape: 'shield', bg: '#3a3a3a', fg: '#f2c21a', ac: '#ffffff' },
    SKYWARD: { tag: 'DRONES', shape: 'star', bg: '#2a9df4', fg: '#ffffff', ac: '#0b2f4a' },
    TURBOLUBE: { tag: 'SYNTHETIC OIL', shape: 'oval', bg: '#111111', fg: '#38e1ff', ac: '#ffffff' },
    'NITRO X': { tag: 'ADDITIVES', shape: 'bolt', bg: '#5a0fa0', fg: '#ffffff', ac: '#38ff9a' },
    BRAKEFORCE: { tag: 'BRAKE SYSTEMS', shape: 'box', bg: '#ffffff', fg: '#c0121a', ac: '#111111' },
    VELOCITY: { tag: 'BIKES', shape: 'slant', bg: '#111111', fg: '#ff4fd8', ac: '#ffffff' },
    AMERICANA: { tag: 'DINER', shape: 'star', bg: '#0b2f78', fg: '#ffffff', ac: '#e0222a' },
  };
  const SMALL = ['SPARKPRO', 'GRIPLINE', 'FILTRA', 'SHOCKWAVE', 'CHROMEX', 'AXLEMAX', 'GASKETCO', 'TORQ'];
  const DESIGNS = [
    { id: 'classic', title: 'Classic stripe' }, { id: 'arrow', title: 'Arrow' }, { id: 'split', title: 'Two-tone split' },
    { id: 'flame', title: 'Flames' }, { id: 'wave', title: 'Wave' }, { id: 'band', title: 'Lower band' },
    { id: 'twenty', title: 'Special #20 (gold)' },
  ];

  const css = c => 'rgb(' + Math.round(c[0] * 255) + ',' + Math.round(c[1] * 255) + ',' + Math.round(c[2] * 255) + ')';
  const lum = c => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
  const shade = (c, k) => c.map(x => Math.max(0, Math.min(1, x * k)));
  const mixc = (a, b, t) => a.map((x, i) => x + (b[i] - x) * t);
  const FONT = '"Arial Black", "Helvetica Neue", Arial, sans-serif';

  // ---------------------------------------------------------------- where the panels are
  // Per mesh: bounds, belt line, windscreen and back light, roof, and the texture coordinates of every triangle.
  function layout(vis, axles) {
    const v = vis.v, n = vis.interior, T = vis.t, m = vis.m, nt = vis.nt;
    let xMin = 1e9, xMax = -1e9, yMin = 1e9, yMax = -1e9, zLo = 1e9, zHi = -1e9;
    for (let i = 0; i < n; i++) {
      xMin = Math.min(xMin, v[i * 3]); xMax = Math.max(xMax, v[i * 3]); yMin = Math.min(yMin, v[i * 3 + 1]); yMax = Math.max(yMax, v[i * 3 + 1]);
      zLo = Math.min(zLo, v[i * 3 + 2]); zHi = Math.max(zHi, v[i * 3 + 2]);
    }
    const W = xMax - xMin, H = yMax - yMin, L = zHi - zLo, zMid = (zLo + zHi) / 2;
    let glassFront = zMid, glassRear = zMid, belt = yMax, roof0 = 1e9, roof1 = -1e9;
    for (let t = 0; t < nt; t++) {
      if (T[t * 3] >= n) continue;
      for (let e = 0; e < 3; e++) {
        const i = T[t * 3 + e], x = v[i * 3], y = v[i * 3 + 1], z = v[i * 3 + 2];
        if (m[t] === 1) {
          glassFront = Math.max(glassFront, z); glassRear = Math.min(glassRear, z);
          if (Math.abs(x) > 0.6 * xMax) belt = Math.min(belt, y);
        } else if ((m[t] === 0 || m[t] === 10 || m[t] === 11) && y > yMax - 0.07) { roof0 = Math.min(roof0, z); roof1 = Math.max(roof1, z); }
      }
    }
    if (belt > yMax - 0.1) belt = yMin + H * 0.6;
    if (roof0 > roof1) { roof0 = zMid - 0.5; roof1 = zMid + 0.5; }
    const g = { xMin, xMax, yMin, yMax, zLo, zHi, W, H, L, belt, glassFront, glassRear, roof0, roof1, noseTop: yMin, tailTop: yMin };
    // wheel arches (cm from the front): front and rear axle, tyre radius
    const ax = axles || [zHi - L * 0.25, zLo + L * 0.23, 0.34];
    g.front = (zHi - ax[0]) * 100; g.rear = (zHi - ax[1]) * 100; g.arch = ax[2] * 100 + 6;
    // texture coordinates: one projection per triangle, chosen from its rest normal
    const uv = new Float32Array(nt * 6), has = new Uint8Array(nt);
    const P = (reg, x, y, z) => {
      if (reg === 0) return [(zHi - z) / L * 512, (yMax - y) / H * 112];
      if (reg === 1) return [(z - zLo) / L * 512, 112 + (yMax - y) / H * 112];
      if (reg === 2) return [(z - zLo) / L * 512, 224 + (x - xMin) / W * 192];
      if (reg === 3) return [(xMax - x) / W * 256, 416 + (yMax - y) / H * 96];
      return [256 + (x - xMin) / W * 256, 416 + (yMax - y) / H * 96];
    };
    for (let t = 0; t < nt; t++) {
      const mt = m[t];
      if (!(mt === 0 || mt === 10 || mt === 11) || T[t * 3] >= n) continue;
      const a = T[t * 3] * 3, b = T[t * 3 + 1] * 3, c = T[t * 3 + 2] * 3;
      const ux = v[b] - v[a], uy = v[b + 1] - v[a + 1], uz = v[b + 2] - v[a + 2], wx = v[c] - v[a], wy = v[c + 1] - v[a + 1], wz = v[c + 2] - v[a + 2];
      const nx = Math.abs(uy * wz - uz * wy), ny = Math.abs(uz * wx - ux * wz), nz = Math.abs(ux * wy - uy * wx);
      const cx = (v[a] + v[b] + v[c]) / 3, cy = (v[a + 1] + v[b + 1] + v[c + 1]) / 3, cz = (v[a + 2] + v[b + 2] + v[c + 2]) / 3;
      let reg;
      if (ny >= nx && ny >= nz) { if (cy < yMin + H * 0.4) continue; reg = 2; }
      else if (nx >= nz) reg = cx < 0 ? 0 : 1;
      else { reg = cz > zMid ? 3 : 4; if (reg === 3) g.noseTop = Math.max(g.noseTop, cy); else g.tailTop = Math.max(g.tailTop, cy); }
      has[t] = 1;
      for (let e = 0; e < 3; e++) {
        const i = T[t * 3 + e] * 3, q = P(reg, v[i], v[i + 1], v[i + 2]);
        uv[t * 6 + e * 2] = q[0] / SIZE; uv[t * 6 + e * 2 + 1] = q[1] / SIZE;
      }
    }
    g.uv = uv; g.has = has;
    return g;
  }

  // ---------------------------------------------------------------- drawing frames (all in centimetres)
  // Side "shape" frame: x = cm from the front bumper, y = cm down from the top of the car; mirrored on the right
  // side so a shape that points forward points forward on both sides.
  function sideShape(ctx, g, right) {
    const sx = 512 / g.L / 100, sy = 112 / g.H / 100;
    if (right) ctx.setTransform(-sx, 0, 0, sy, 512, 112); else ctx.setTransform(sx, 0, 0, sy, 0, 0);
  }
  // Side "text" frame centred at (cm from front, cm from top), lettering upright for someone standing beside the car.
  function sideText(ctx, g, right, x, y) {
    const sx = 512 / g.L / 100, sy = 112 / g.H / 100;
    const X = right ? (g.L * 100 - x) * sx : x * sx, Y = (right ? 112 : 0) + y * sy;
    ctx.setTransform(sx, 0, 0, sy, X, Y);
  }
  // Top frame for shapes: x = cm from the front, y = cm across (car x, left negative).
  function topShape(ctx, g) {
    const su = 512 / g.L / 100, sv = 192 / g.W / 100;
    ctx.setTransform(-su, 0, 0, sv, 512, 224 - g.xMin * 100 * sv);
  }
  // Top frame for text centred at (cm from front, cm across), read by someone standing at the front, rear, left or right.
  function topText(ctx, g, viewer, x, y) {
    const su = 512 / g.L / 100, sv = 192 / g.W / 100, X = 512 - x * su, Y = 224 + (y - g.xMin * 100) * sv;
    if (viewer === 'front') ctx.setTransform(0, -sv, su, 0, X, Y);
    else if (viewer === 'rear') ctx.setTransform(0, sv, -su, 0, X, Y);
    else if (viewer === 'right') ctx.setTransform(su, 0, 0, sv, X, Y);
    else ctx.setTransform(-su, 0, 0, -sv, X, Y);
  }
  // Nose and tail: centred at (cm across from the centre line, cm down from the top), upright for someone facing that end.
  function endText(ctx, g, rear, x, y) {
    const fu = 256 / g.W / 100, fv = 96 / g.H / 100;
    const X = rear ? 256 + (x - g.xMin * 100) * fu : (g.xMax * 100 - x) * fu;
    ctx.setTransform(fu, 0, 0, fv, X, 416 + y * fv);
  }
  function clip(ctx, r) { ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.beginPath(); ctx.rect(r[0] + 1, r[1] + 1, r[2] - 2, r[3] - 2); ctx.clip(); }

  // ---------------------------------------------------------------- lettering
  function fitFont(ctx, text, maxW, h, weight, italic) {
    let size = h;
    ctx.font = (italic ? 'italic ' : '') + (weight || 900) + ' ' + size + 'px ' + FONT;
    const w = ctx.measureText(text).width;
    if (w > maxW) { size = h * maxW / w; ctx.font = (italic ? 'italic ' : '') + (weight || 900) + ' ' + size + 'px ' + FONT; }
    return size;
  }
  function text(ctx, s, maxW, h, fill, stroke, strokeW, italic) {
    const size = fitFont(ctx, s, maxW, h, 900, italic);
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    if (stroke) { ctx.lineJoin = 'round'; ctx.lineWidth = size * (strokeW || 0.14); ctx.strokeStyle = stroke; ctx.strokeText(s, 0, size * 0.04); }
    ctx.fillStyle = fill; ctx.fillText(s, 0, size * 0.04);
  }
  // A racing number: thick outline in two colours, slanted; the #20 scheme gets gold with a shine.
  function number(ctx, num, h, liv, maxW) {
    const s = String(num), twenty = liv.design === 'twenty';
    const size = fitFont(ctx, s, maxW || h * 1.6, h, 900, true);
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.lineJoin = 'round';
    const y = size * 0.05;
    if (twenty) {
      ctx.lineWidth = size * 0.3; ctx.strokeStyle = '#000'; ctx.strokeText(s, 0, y);
      ctx.lineWidth = size * 0.14; ctx.strokeStyle = '#fff6d0'; ctx.strokeText(s, 0, y);
      const gr = ctx.createLinearGradient(0, -size / 2, 0, size / 2);
      gr.addColorStop(0, '#fff3b0'); gr.addColorStop(0.42, '#f2c230'); gr.addColorStop(0.5, '#b8860b'); gr.addColorStop(0.75, '#f7d04a'); gr.addColorStop(1, '#8a5a08');
      ctx.fillStyle = gr; ctx.fillText(s, 0, y);
      return;
    }
    const c1 = liv.c1, c2 = liv.c2, contrast = Math.abs(lum(c1) - lum(c2)) > 0.3;
    const fill = contrast ? c2 : (lum(c1) > 0.5 ? [0.05, 0.05, 0.06] : [1, 1, 1]);
    const edge = lum(fill) > 0.5 ? [0.04, 0.04, 0.05] : [1, 1, 1];
    ctx.lineWidth = size * 0.26; ctx.strokeStyle = css(lum(c1) > 0.55 ? [0.05, 0.05, 0.06] : [1, 1, 1]); ctx.strokeText(s, 0, y);
    ctx.lineWidth = size * 0.12; ctx.strokeStyle = css(edge); ctx.strokeText(s, 0, y);
    ctx.fillStyle = css(fill); ctx.fillText(s, 0, y);
  }

  // ---------------------------------------------------------------- sponsor logos, centred at the origin, w x h cm
  function rr(ctx, x, y, w, h, r) { ctx.beginPath(); ctx.moveTo(x + r, y); ctx.arcTo(x + w, y, x + w, y + h, r); ctx.arcTo(x + w, y + h, x, y + h, r); ctx.arcTo(x, y + h, x, y, r); ctx.arcTo(x, y, x + w, y, r); ctx.closePath(); }
  function star(ctx, cx, cy, r, k) { ctx.beginPath(); for (let i = 0; i < 10; i++) { const a = -Math.PI / 2 + i * Math.PI / 5, q = i % 2 ? r * (k || 0.45) : r; ctx.lineTo(cx + Math.cos(a) * q, cy + Math.sin(a) * q); } ctx.closePath(); }
  function icon(ctx, shape, cx, cy, s, st) {
    ctx.fillStyle = st.ac; ctx.strokeStyle = st.ac;
    if (shape === 'bolt') { ctx.beginPath(); ctx.moveTo(cx + s * 0.15, cy - s * 0.5); ctx.lineTo(cx - s * 0.3, cy + s * 0.08); ctx.lineTo(cx - s * 0.02, cy + s * 0.08); ctx.lineTo(cx - s * 0.15, cy + s * 0.5); ctx.lineTo(cx + s * 0.3, cy - s * 0.1); ctx.lineTo(cx + s * 0.02, cy - s * 0.1); ctx.closePath(); ctx.fill(); }
    else if (shape === 'star') { star(ctx, cx, cy, s * 0.5); ctx.fill(); }
    else if (shape === 'mountain') { ctx.beginPath(); ctx.moveTo(cx - s * 0.55, cy + s * 0.4); ctx.lineTo(cx - s * 0.15, cy - s * 0.35); ctx.lineTo(cx + s * 0.05, cy); ctx.lineTo(cx + s * 0.25, cy - s * 0.2); ctx.lineTo(cx + s * 0.55, cy + s * 0.4); ctx.closePath(); ctx.fill(); }
    else if (shape === 'sun') { ctx.beginPath(); ctx.arc(cx, cy, s * 0.24, 0, Math.PI * 2); ctx.fill(); ctx.lineWidth = s * 0.07; for (let i = 0; i < 8; i++) { const a = i * Math.PI / 4; ctx.beginPath(); ctx.moveTo(cx + Math.cos(a) * s * 0.33, cy + Math.sin(a) * s * 0.33); ctx.lineTo(cx + Math.cos(a) * s * 0.5, cy + Math.sin(a) * s * 0.5); ctx.stroke(); } }
    else if (shape === 'leaf') { ctx.beginPath(); ctx.ellipse(cx, cy, s * 0.22, s * 0.48, 0.6, 0, Math.PI * 2); ctx.fill(); }
    else if (shape === 'flame') { ctx.beginPath(); ctx.moveTo(cx, cy + s * 0.5); ctx.bezierCurveTo(cx - s * 0.5, cy + s * 0.3, cx - s * 0.2, cy - s * 0.2, cx + s * 0.05, cy - s * 0.55); ctx.bezierCurveTo(cx + s * 0.1, cy - s * 0.15, cx + s * 0.45, cy, cx + s * 0.3, cy + s * 0.3); ctx.closePath(); ctx.fill(); }
    else if (shape === 'moon') { ctx.beginPath(); ctx.arc(cx, cy, s * 0.42, 0.6, Math.PI * 2 - 0.6); ctx.arc(cx + s * 0.2, cy, s * 0.32, Math.PI * 2 - 0.9, 0.9, true); ctx.closePath(); ctx.fill(); }
    else if (shape === 'globe') { ctx.lineWidth = s * 0.07; ctx.beginPath(); ctx.arc(cx, cy, s * 0.42, 0, Math.PI * 2); ctx.stroke(); ctx.beginPath(); ctx.ellipse(cx, cy, s * 0.18, s * 0.42, 0, 0, Math.PI * 2); ctx.stroke(); ctx.beginPath(); ctx.moveTo(cx - s * 0.42, cy); ctx.lineTo(cx + s * 0.42, cy); ctx.stroke(); }
    else if (shape === 'shield') { ctx.beginPath(); ctx.moveTo(cx - s * 0.38, cy - s * 0.45); ctx.lineTo(cx + s * 0.38, cy - s * 0.45); ctx.lineTo(cx + s * 0.35, cy + s * 0.05); ctx.quadraticCurveTo(cx, cy + s * 0.55, cx, cy + s * 0.55); ctx.quadraticCurveTo(cx - s * 0.35, cy + s * 0.3, cx - s * 0.35, cy + s * 0.05); ctx.closePath(); ctx.fill(); }
    else if (shape === 'wave') { ctx.lineWidth = s * 0.1; for (let k = 0; k < 2; k++) { ctx.beginPath(); for (let i = 0; i <= 12; i++) { const x = cx - s * 0.5 + i * s / 12; ctx.lineTo(x, cy - s * 0.12 + k * s * 0.3 + Math.sin(i / 12 * Math.PI * 2) * s * 0.12); } ctx.stroke(); } }
  }
  function logo(ctx, name, w, h) {
    const st = SPONSORS[name] || { tag: '', shape: 'box', bg: '#fff', fg: '#111', ac: '#e0222a' };
    const x = -w / 2, y = -h / 2;
    ctx.save();
    if (st.shape === 'oval') { ctx.beginPath(); ctx.ellipse(0, 0, w / 2, h / 2, 0, 0, Math.PI * 2); ctx.fillStyle = st.bg; ctx.fill(); ctx.lineWidth = h * 0.07; ctx.strokeStyle = st.ac; ctx.stroke(); }
    else if (st.shape === 'slant') { ctx.beginPath(); ctx.moveTo(x + h * 0.3, y); ctx.lineTo(x + w, y); ctx.lineTo(x + w - h * 0.3, y + h); ctx.lineTo(x, y + h); ctx.closePath(); ctx.fillStyle = st.bg; ctx.fill(); ctx.fillStyle = st.ac; ctx.fillRect(x + h * 0.15, y + h * 0.84, w - h * 0.3, h * 0.08); }
    else { rr(ctx, x, y, w, h, st.shape === 'box' ? h * 0.08 : h * 0.3); ctx.fillStyle = st.bg; ctx.fill(); ctx.lineWidth = h * 0.06; ctx.strokeStyle = st.ac; ctx.stroke(); }
    const hasIcon = ['bolt', 'star', 'mountain', 'sun', 'leaf', 'flame', 'moon', 'globe', 'shield', 'wave'].includes(st.shape) && w > h * 2.2;
    const left = hasIcon ? h * 0.75 : 0, tagH = st.tag && h > 6 ? h * 0.2 : 0;
    if (hasIcon) icon(ctx, st.shape, x + h * 0.48, 0, h * 0.75, st);
    ctx.translate(left / 2, tagH ? -h * 0.1 : 0);
    text(ctx, name, (w - left) * 0.86, h * (tagH ? 0.5 : 0.62), st.fg, null, 0, st.shape === 'slant' || st.shape === 'bolt');
    if (tagH) { ctx.translate(0, h * 0.37); fitFont(ctx, st.tag, (w - left) * 0.8, tagH, 700); ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.fillStyle = st.fg; ctx.fillText(st.tag, 0, 0); }
    ctx.restore();
  }
  // the block of small product decals on the front fender
  function contingency(ctx, w, h, seed) {
    const cols = 3, rows = 2, cw = w / cols, ch = h / rows;
    for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) {
      const name = SMALL[(seed + r * cols + c) % SMALL.length];
      ctx.save(); ctx.translate(-w / 2 + cw * (c + 0.5), -h / 2 + ch * (r + 0.5));
      rr(ctx, -cw * 0.46, -ch * 0.42, cw * 0.92, ch * 0.84, 1.2); ctx.fillStyle = (r + c) % 2 ? '#ffffff' : '#111111'; ctx.fill();
      text(ctx, name, cw * 0.8, ch * 0.42, (r + c) % 2 ? ['#c0121a', '#0b3a7a', '#111111'][c] : ['#ffd21a', '#ffffff', '#38e1ff'][c]);
      ctx.restore();
    }
  }

  // ---------------------------------------------------------------- paint schemes on the sides and the top
  function schemeSide(ctx, g, liv, right) {
    const L = g.L * 100, H = g.H * 100, top = (g.yMax - g.belt) * 100, bot = H - 4, body = bot - top;
    const c2 = css(liv.c2), d = liv.design;
    sideShape(ctx, g, right);
    ctx.fillStyle = c2;
    if (d === 'classic') { ctx.fillRect(0, top + body * 0.18, L, body * 0.2); ctx.fillStyle = css(mixc(liv.c2, [1, 1, 1], 0.5)); ctx.fillRect(0, top + body * 0.42, L, body * 0.035); }
    else if (d === 'arrow') { ctx.beginPath(); ctx.moveTo(L * 0.06, top + body * 0.45); ctx.lineTo(L * 0.42, top + body * 0.05); ctx.lineTo(L, top + body * 0.05); ctx.lineTo(L, top + body * 0.32); ctx.lineTo(L * 0.5, top + body * 0.32); ctx.lineTo(L * 0.3, top + body * 0.6); ctx.lineTo(L * 0.5, top + body * 0.88); ctx.lineTo(L, top + body * 0.88); ctx.lineTo(L, bot + 4); ctx.lineTo(L * 0.42, bot + 4); ctx.closePath(); ctx.fill(); }
    else if (d === 'split') { ctx.beginPath(); ctx.moveTo(L * 0.52, -10); ctx.lineTo(L + 5, -10); ctx.lineTo(L + 5, H + 5); ctx.lineTo(L * 0.4, H + 5); ctx.closePath(); ctx.fill(); ctx.fillStyle = '#ffffff'; ctx.beginPath(); ctx.moveTo(L * 0.5, -10); ctx.lineTo(L * 0.52, -10); ctx.lineTo(L * 0.4, H + 5); ctx.lineTo(L * 0.38, H + 5); ctx.closePath(); ctx.fill(); }
    else if (d === 'flame') {
      const hot = css(mixc(liv.c2, [1, 0.85, 0.2], 0.55));
      for (let k = 0; k < 5; k++) {
        const y0 = top + body * (0.15 + k * 0.17), reach = L * (0.38 + 0.12 * Math.sin(k * 2.1 + 1)), th = body * 0.17;
        ctx.beginPath(); ctx.moveTo(0, y0 - th); ctx.bezierCurveTo(reach * 0.4, y0 - th * 1.2, reach * 0.7, y0 - th * 0.2, reach, y0 - th * 1.4);
        ctx.bezierCurveTo(reach * 0.8, y0 + th * 0.2, reach * 0.5, y0 + th * 0.9, 0, y0 + th); ctx.closePath();
        const gr = ctx.createLinearGradient(0, 0, reach, 0); gr.addColorStop(0, hot); gr.addColorStop(1, c2); ctx.fillStyle = gr; ctx.fill();
      }
    }
    else if (d === 'wave') { ctx.beginPath(); ctx.moveTo(0, bot + 4); for (let i = 0; i <= 40; i++) { const x = L * i / 40; ctx.lineTo(x, top + body * (0.55 + 0.3 * Math.sin(i / 40 * Math.PI * 2.2 + 0.4))); } ctx.lineTo(L, bot + 4); ctx.closePath(); ctx.fill(); }
    else if (d === 'band') { ctx.fillRect(0, top + body * 0.55, L, body); ctx.fillStyle = '#ffffff'; ctx.fillRect(0, top + body * 0.5, L, body * 0.03); }
    else if (d === 'twenty') {
      // gold rays out of the door number, gold pinstripes, a chequered strip along the rocker, a row of stars behind
      const cx = L * 0.5, cy = top + body * 0.5;
      ctx.save(); ctx.globalAlpha = 0.55; ctx.fillStyle = c2;
      for (let k = 0; k < 14; k++) { const a = k / 14 * Math.PI * 2, a2 = a + 0.1; ctx.beginPath(); ctx.moveTo(cx, cy); ctx.lineTo(cx + Math.cos(a) * L, cy + Math.sin(a) * L); ctx.lineTo(cx + Math.cos(a2) * L, cy + Math.sin(a2) * L); ctx.closePath(); ctx.fill(); }
      ctx.restore();
      ctx.fillStyle = c2; ctx.fillRect(0, top + 2, L, 1.6); ctx.fillRect(0, bot - 8, L, 1.6);
      const sq = 4;
      for (let x = 0; x < L; x += sq) for (let r = 0; r < 2; r++) { ctx.fillStyle = ((x / sq | 0) + r) % 2 ? '#111' : '#fff'; ctx.fillRect(x, bot - 6 + r * sq * 0.5, sq, sq * 0.5); }
      ctx.fillStyle = c2; for (let k = 0; k < 5; k++) { star(ctx, L * 0.83 + k * 7 - 14, top + body * 0.12, 2.6); ctx.fill(); }
    }
  }
  function schemeTop(ctx, g, liv) {
    const L = g.L * 100, W = g.W * 100, c2 = css(liv.c2), d = liv.design, x0 = g.xMin * 100;
    topShape(ctx, g);
    ctx.fillStyle = c2;
    if (d === 'classic') { ctx.fillRect(0, -16, L, 9); ctx.fillRect(0, 7, L, 9); }
    else if (d === 'arrow') { ctx.beginPath(); ctx.moveTo(0, 0); ctx.lineTo(L * 0.25, -W * 0.5); ctx.lineTo(L * 0.25 + 18, -W * 0.5); ctx.lineTo(18, 0); ctx.lineTo(L * 0.25 + 18, W * 0.5); ctx.lineTo(L * 0.25, W * 0.5); ctx.closePath(); ctx.fill(); }
    else if (d === 'split') { ctx.fillRect(L * 0.46, x0 - 5, L, W + 10); }
    else if (d === 'flame') { ctx.fillStyle = css(mixc(liv.c2, [1, 0.85, 0.2], 0.4)); for (let k = -2; k <= 2; k++) { ctx.beginPath(); ctx.moveTo(0, k * 18 - 7); ctx.quadraticCurveTo(L * 0.18, k * 18 - 10, L * (0.2 + 0.04 * Math.cos(k)), k * 18); ctx.quadraticCurveTo(L * 0.18, k * 18 + 10, 0, k * 18 + 7); ctx.fill(); } }
    else if (d === 'wave') { ctx.fillRect(L * 0.75, x0 - 5, L, W + 10); }
    else if (d === 'twenty') { ctx.fillRect(0, -3.5, L, 1.4); ctx.fillRect(0, 2.1, L, 1.4); }
  }

  // ---------------------------------------------------------------- the whole livery of one car
  function paint(ctx, g, liv) {
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, SIZE, SIZE);
    const L = g.L * 100, H = g.H * 100, top = (g.yMax - g.belt) * 100, bot = H - 4, body = bot - top;
    const num = liv.num, twenty = liv.design === 'twenty';
    // panels along the side, in cm from the front: between the arches the door with its number, the rear quarter
    // behind it, the fender ahead of it, and the tail panel behind the rear wheel
    const zoneA = g.front + g.arch, zoneB = g.rear - g.arch, span = zoneB - zoneA;
    const doorX = zoneA + span * 0.47, numW = span * 0.4, quarterX = zoneA + span * 0.83, quarterW = span * 0.3;
    const fenderX = zoneA + span * 0.1, tailX = (g.rear + g.arch * 0.8 + L) / 2, tailW = Math.max(10, L - g.rear - g.arch * 0.8);
    for (const right of [false, true]) {
      ctx.save(); clip(ctx, right ? R.sr : R.sl);
      schemeSide(ctx, g, liv, right);
      // the door number, with the car name above it
      const nh = body * 0.72;
      sideText(ctx, g, right, doorX, top + body * 0.58); number(ctx, num, nh, liv, numW);
      sideText(ctx, g, right, doorX, top + body * 0.1);
      text(ctx, (liv.name || '').toUpperCase(), numW, Math.max(5, body * 0.11), '#ffffff', '#111111', 0.22);
      // main sponsor on the rear quarter panel with the team above it, the associate sponsor on the tail panel
      sideText(ctx, g, right, quarterX, top + body * 0.52); logo(ctx, liv.sp1, quarterW, body * 0.36);
      sideText(ctx, g, right, quarterX, top + body * 0.14);
      text(ctx, (liv.team || '').toUpperCase(), quarterW * 1.05, Math.max(5, body * 0.1), twenty ? css(liv.c2) : '#ffffff', '#111111', 0.22);
      sideText(ctx, g, right, tailX, top + body * 0.3); logo(ctx, liv.sp2, tailW * 0.85, body * 0.22);
      // front fender: contingency decals behind the front wheel
      sideText(ctx, g, right, fenderX, top + body * 0.45); contingency(ctx, span * 0.15, body * 0.34, num);
      ctx.restore();
    }
    // top: hood, roof, deck lid
    ctx.save(); clip(ctx, R.top);
    schemeTop(ctx, g, liv);
    const hood0 = (g.zHi - g.glassFront) * 100, hoodX = hood0 * 0.5, W = g.W * 100;
    const roofX = (g.zHi - (g.roof0 + g.roof1) / 2) * 100, roofLen = (g.roof1 - g.roof0) * 100;
    const deckX = (g.zHi - g.glassRear) * 100, deckMid = (deckX + L) / 2;
    if (twenty) {
      // the big gold 20 on the hood, in a ring of stars, the main sponsor ahead of it
      topText(ctx, g, 'front', hood0 * 0.62, 0);
      ctx.beginPath(); ctx.arc(0, 0, hood0 * 0.3, 0, Math.PI * 2); ctx.lineWidth = 2.2; ctx.strokeStyle = css(liv.c2); ctx.stroke();
      ctx.fillStyle = css(liv.c2); for (let k = 0; k < 10; k++) { const a = -Math.PI / 2 + k * Math.PI / 5; star(ctx, Math.cos(a) * hood0 * 0.36, Math.sin(a) * hood0 * 0.36, 2.4); ctx.fill(); }
      number(ctx, num, hood0 * 0.42, liv, W * 0.6);
      topText(ctx, g, 'front', hood0 * 0.2, 0); logo(ctx, liv.sp1, W * 0.62, hood0 * 0.2);
    } else {
      topText(ctx, g, 'front', hoodX * 0.88, 0); logo(ctx, liv.sp1, W * 0.74, hood0 * 0.42);
      topText(ctx, g, 'front', hood0 * 0.86, 0); number(ctx, num, hood0 * 0.2, liv, W * 0.3);
    }
    // the roof number, read from the passenger side
    topText(ctx, g, 'right', roofX, 0);
    if (twenty) { ctx.beginPath(); ctx.arc(0, 0, Math.min(roofLen, W) * 0.38, 0, Math.PI * 2); ctx.fillStyle = 'rgba(0,0,0,0.85)'; ctx.fill(); ctx.lineWidth = 2; ctx.strokeStyle = css(liv.c2); ctx.stroke(); }
    number(ctx, num, Math.min(W * 0.58, roofLen * 0.75), liv, roofLen * 0.95);
    // deck lid: team and associate sponsor, read from behind
    topText(ctx, g, 'rear', deckMid, 0); text(ctx, (liv.team || '').toUpperCase(), W * 0.7, Math.max(4, (L - deckX) * 0.22), '#ffffff', '#111111', 0.2);
    ctx.restore();
    // nose and tail
    const noseY = (g.yMax - g.noseTop) * 100, tailY = (g.yMax - g.tailTop) * 100;
    ctx.save(); clip(ctx, R.fr);
    endText(ctx, g, false, 0, noseY + 9); logo(ctx, liv.sp1, W * 0.5, 12);
    ctx.restore();
    ctx.save(); clip(ctx, R.rr);
    endText(ctx, g, true, 0, tailY + 12); number(ctx, num, 20, liv, W * 0.3);
    ctx.restore();
    ctx.setTransform(1, 0, 0, 1, 0, 0);
  }

  // ---------------------------------------------------------------- a patrol car (a made-up, generic police force)
  // 'police': black car, white doors with POLICE on them, a unit number on the roof for the helicopter; 'police_jp': white
  // over black; 'police_ru': a white car with a blue band along the sides. The lettering is in English like the rest of the game.
  function paintPolice(ctx, g, style, base) {
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, SIZE, SIZE);
    const L = g.L * 100, H = g.H * 100, top = (g.yMax - g.belt) * 100, bot = H - 4, body = bot - top, W = g.W * 100;
    const zoneA = g.front + g.arch, zoneB = g.rear - g.arch, span = zoneB - zoneA, doorX = zoneA + span * 0.5;
    const white = '#f2f3f4', black = '#0c0d0f', blue = '#173c9c', unit = String(10 + Math.floor(Math.random() * 80));
    const jp = style === 'police_jp', ru = style === 'police_ru';
    for (const right of [false, true]) {
      ctx.save(); clip(ctx, right ? R.sr : R.sl);
      sideShape(ctx, g, right);
      let ink = black;
      if (jp) { ctx.fillStyle = white; ctx.fillRect(-5, -10, L + 10, top + body * 0.4 + 10); ink = black; }
      else if (ru) {
        ctx.fillStyle = blue; ctx.fillRect(-5, top + body * 0.34, L + 10, body * 0.3);
        ctx.fillStyle = white; ctx.fillRect(-5, top + body * 0.36, L + 10, body * 0.012); ctx.fillRect(-5, top + body * 0.62, L + 10, body * 0.012);
        ink = white;
      } else {
        // the white doors, with a thin dark pinstripe framing them
        ctx.fillStyle = white; ctx.fillRect(zoneA - 6, -10, span + 12, H + 20);
        ctx.fillStyle = '#9aa3ad'; ctx.fillRect(zoneA - 6, top + body * 0.7, span + 12, body * 0.02);
      }
      // POLICE across the doors
      sideText(ctx, g, right, doorX, top + body * (jp ? 0.2 : ru ? 0.49 : 0.42));
      text(ctx, 'POLICE', span * (ru ? 0.9 : 0.8), body * (ru ? 0.22 : 0.3), ink, null);
      // a shield badge on the front door, the unit number on the rear quarter
      if (!ru) {
        sideText(ctx, g, right, zoneA + span * 0.2, top + body * (jp ? 0.62 : 0.72));
        ctx.beginPath(); ctx.moveTo(-4, -5); ctx.lineTo(4, -5); ctx.lineTo(4, 1); ctx.quadraticCurveTo(4, 5, 0, 7); ctx.quadraticCurveTo(-4, 5, -4, 1); ctx.closePath();
        ctx.fillStyle = '#c9a63c'; ctx.fill(); ctx.lineWidth = 0.8; ctx.strokeStyle = '#6b5414'; ctx.stroke();
      }
      sideText(ctx, g, right, zoneB + (L - zoneB) * 0.35, top + body * 0.5);
      text(ctx, unit, (L - zoneB) * 0.5, body * 0.22, jp ? white : ru ? white : white, jp ? null : null);
      ctx.restore();
    }
    // top: white roof with the unit number, read from the air (the Japanese car is white on top all over)
    ctx.save(); clip(ctx, R.top);
    topShape(ctx, g);
    const roofX = (g.zHi - (g.roof0 + g.roof1) / 2) * 100, roofLen = (g.roof1 - g.roof0) * 100;
    if (jp) { ctx.fillStyle = white; ctx.fillRect(-10, g.xMin * 100 - 10, L + 20, W + 20); }
    else if (!ru) { ctx.fillStyle = white; ctx.fillRect(roofX - roofLen * 0.5 - 4, g.xMin * 100 - 10, roofLen + 8, W + 20); }
    topText(ctx, g, 'right', roofX, 0); text(ctx, unit, roofLen * 0.8, Math.min(W * 0.5, roofLen * 0.6), black, null);
    const hood0 = (g.zHi - g.glassFront) * 100;
    if (ru || jp) { topText(ctx, g, 'front', hood0 * 0.55, 0); text(ctx, 'POLICE', W * 0.6, hood0 * 0.16, ru ? blue : black, null); }
    const deckX = (g.zHi - g.glassRear) * 100;
    topText(ctx, g, 'rear', (deckX + L) / 2, 0); text(ctx, 'POLICE', W * 0.5, Math.max(4, (L - deckX) * 0.2), jp ? black : ru ? blue : white, null);
    ctx.restore();
    // the tail: POLICE
    const tailY = (g.yMax - g.tailTop) * 100;
    ctx.save(); clip(ctx, R.rr);
    endText(ctx, g, true, 0, tailY + 10); text(ctx, 'POLICE', W * 0.45, 9, ru ? blue : white, null);   // (the Japanese car's tail is black down there too)
    ctx.restore();
    ctx.setTransform(1, 0, 0, 1, 0, 0);
  }

  return { SIZE, SPONSORS, DESIGNS, layout, paint, paintPolice, css };
})();
