'use strict';
// Static scenery of a map: terrain, water, roads, bridges, tunnels, buildings, trees, track furniture.
// Built once per map from the server's map data and kept on the GPU; only the cars change every frame.
// Every vertex carries what it is made of (a surface kind the shader paints in detail: grass and rock, asphalt,
// cobbles, plaster, roof tiles, window glass, leaves ...), coordinates on that surface, and a material.
// Around the camera, grass and low shrubs are scattered on the grassy ground and drawn instanced.
/* global gl, U, SUN, MT, matId, hash */

const MapView = (() => {
  // surface kinds, as the shader reads them from the third texture coordinate (-kind)
  const K = { none: 1, terrain: 2, asphalt: 3, cobble: 4, gravel: 5, race: 6, concrete: 7, plaster: 8, roof: 9, glass: 10, leaves: 11, bark: 12, stone: 13, paint: 14, metal: 15, louvre: 16, parking: 17, office: 18, apartment: 19, paddy: 20 };
  const VF = 14;   // position, normal, colour, (u, v, -kind), material

  // ---------------------------------------------------------------- mesh building
  class Mesh {
    constructor() { this.d = new Float32Array(VF * 65536); this.n = 0; this.ix = new Uint32Array(65536); this.ni = 0; this.kind = K.none; this.mat = null; this.base = 0; }
    set(kind, mat, base) { this.kind = kind; this.mat = mat || null; if (base !== undefined) this.base = base; return this; }
    // a vertex (returns its index); every triangle is three indices
    v(p, n, col, u, w) {
      if ((this.n + 1) * VF > this.d.length) { const g = new Float32Array(this.d.length * 2); g.set(this.d); this.d = g; }
      const d = this.d, o = this.n * VF;
      d[o] = p[0]; d[o + 1] = p[1]; d[o + 2] = p[2]; d[o + 3] = n[0]; d[o + 4] = n[1]; d[o + 5] = n[2]; d[o + 6] = col[0]; d[o + 7] = col[1]; d[o + 8] = col[2]; d[o + 9] = col[3] === undefined ? 1 : col[3];
      d[o + 10] = u; d[o + 11] = w; d[o + 12] = -this.kind; d[o + 13] = this.mat ? matId(this.mat) : 0;
      return this.n++;
    }
    i3(a, b, c) {
      if (this.ni + 3 > this.ix.length) { const g = new Uint32Array(this.ix.length * 2); g.set(this.ix); this.ix = g; }
      this.ix[this.ni++] = a; this.ix[this.ni++] = b; this.ix[this.ni++] = c;
    }
    // one flat-shaded triangle; surface coordinates: given, or along the face (horizontal) and up from the base
    tri(a, b, c, col, ua, ub, uc) {
      const ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2], vx = c[0] - a[0], vy = c[1] - a[1], vz = c[2] - a[2];
      const n = [uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx];
      if (!ua) {
        // the face's horizontal direction: across its normal (or along x for a level face)
        let tx = -n[2], tz = n[0]; const tl = Math.hypot(tx, tz);
        if (tl < 1e-6 * (Math.abs(n[1]) + 1e-9)) { tx = 1; tz = 0; } else { tx /= tl; tz /= tl; }
        const uv = p => [p[0] * tx + p[2] * tz, Math.abs(n[1]) > Math.hypot(n[0], n[2]) * 2 ? p[0] * tz - p[2] * tx : p[1] - this.base];
        ua = uv(a); ub = uv(b); uc = uv(c);
      }
      this.i3(this.v(a, n, col, ua[0], ua[1]), this.v(b, n, col, ub[0], ub[1]), this.v(c, n, col, uc[0], uc[1]));
    }
    quad(a, b, c, d, col, uv) {
      if (uv) { this.tri(a, b, c, col, uv[0], uv[1], uv[2]); this.tri(a, c, d, col, uv[0], uv[2], uv[3]); }
      else { this.tri(a, b, c, col); this.tri(a, c, d, col); }
    }
    // a triangle with its own smooth normals (leaves, trunks)
    triN(a, b, c, na, nb, nc, col, cb, cc) {
      this.i3(this.v(a, na, col, a[0], a[1]), this.v(b, nb, cb || col, b[0], b[1]), this.v(c, nc, cc || col, c[0], c[1]));
    }
    upload() { return gpu(this.d.subarray(0, this.n * VF), this.ix.subarray(0, this.ni)); }
  }
  function gpu(data, index) {
    const vao = gl.createVertexArray(), vb = gl.createBuffer(), ib = gl.createBuffer();
    gl.bindVertexArray(vao);
    gl.bindBuffer(gl.ARRAY_BUFFER, vb); gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, VF * 4, 0);
    gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 3, gl.FLOAT, false, VF * 4, 12);
    gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 4, gl.FLOAT, false, VF * 4, 24);
    gl.enableVertexAttribArray(3); gl.vertexAttribPointer(3, 3, gl.FLOAT, false, VF * 4, 40);
    gl.enableVertexAttribArray(4); gl.vertexAttribPointer(4, 1, gl.FLOAT, false, VF * 4, 52);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ib); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, index, gl.STATIC_DRAW);
    gl.bindVertexArray(null);
    return { vao, count: index.length };
  }

  // rotated box: centre of the base (x, y, z), size w (local x) h d (local z), yaw
  function box(m, x, y, z, w, h, d, yaw, col, top, roll, pitch) {
    const c = Math.cos(yaw), s = Math.sin(yaw), cr = Math.cos(roll || 0), sr = Math.sin(roll || 0), cp = Math.cos(pitch || 0), sp = Math.sin(pitch || 0);
    // roll leans the box about its own z axis, the top tipping towards +x (the outer wall of a banked turn);
    // pitch tilts it about its own x axis, the +z end up (a ramp)
    const P = (lx0, ly0, lz0) => { const lx = lx0 * cr + ly0 * sr, ly1 = -lx0 * sr + ly0 * cr, ly = ly1 * cp + lz0 * sp, lz = lz0 * cp - ly1 * sp; return [x + lx * c + lz * s, y + ly, z - lx * s + lz * c]; };
    const hw = w / 2, hd = d / 2;
    const v = [P(-hw, 0, -hd), P(hw, 0, -hd), P(hw, 0, hd), P(-hw, 0, hd), P(-hw, h, -hd), P(hw, h, -hd), P(hw, h, hd), P(-hw, h, hd)];
    m.quad(v[0], v[1], v[5], v[4], col); m.quad(v[1], v[2], v[6], v[5], col); m.quad(v[2], v[3], v[7], v[6], col); m.quad(v[3], v[0], v[4], v[7], col);
    m.quad(v[4], v[5], v[6], v[7], top || col);
  }
  function cyl(m, x, y, z, r, h, seg, col, top, r2) {
    const rt = r2 === undefined ? r : r2;
    for (let i = 0; i < seg; i++) {
      const a0 = i / seg * Math.PI * 2, a1 = (i + 1) / seg * Math.PI * 2;
      const b0 = [x + Math.cos(a0) * r, y, z + Math.sin(a0) * r], b1 = [x + Math.cos(a1) * r, y, z + Math.sin(a1) * r];
      const t0 = [x + Math.cos(a0) * rt, y + h, z + Math.sin(a0) * rt], t1 = [x + Math.cos(a1) * rt, y + h, z + Math.sin(a1) * rt];
      if (rt > 0.001) { m.quad(b0, b1, t1, t0, col); if (top) m.tri([x, y + h, z], t1, t0, top); }
      else m.tri(b0, b1, [x, y + h, z], col);
    }
  }
  const shade = (c, k) => [c[0] * k, c[1] * k, c[2] * k, 1];
  const rnd = (i) => { const x = Math.sin(i * 127.1 + 311.7) * 43758.5453; return x - Math.floor(x); };

  // ---------------------------------------------------------------- materials of the scenery
  let M = null;
  function mats() {
    if (M) return M;
    M = {
      ground: [0.92, 0, 0, 1], asphalt: [0.8, 0, 0, 1], cobble: [0.62, 0, 0, 1], plaster: [0.86, 0, 0, 1], roof: [0.7, 0, 0, 1], glass: [0.04, 0, 1, 1],
      leaves: [0.75, 0, 0, 1], bark: [0.9, 0, 0, 1], stone: [0.8, 0, 0, 1], paint: [0.55, 0, 0, 1], metal: [0.45, 0.8, 0, 1], dark: [0.6, 0, 0, 0.6],
      wood: [0.7, 0, 0, 1], concrete: [0.85, 0, 0, 1], galvanised: [0.42, 0.9, 0, 1], plastic: [0.5, 0, 0.2, 1],
    };
    return M;
  }

  // ---------------------------------------------------------------- terrain
  const SURF = [[0.24, 0.24, 0.25], [0.5, 0.45, 0.4], [0.62, 0.56, 0.45], [0.36, 0.5, 0.24], [0.84, 0.77, 0.58], [0.55, 0.53, 0.5], [0.66, 0.66, 0.65], [0.62, 0.6, 0.5], [0.9, 0.9, 0.88],
    [0.92, 0.93, 0.96], [0.74, 0.74, 0.76], [0.7, 0.8, 0.86]];   // snow, packed snow, ice
  let grid = null;

  function heightAt(x, z) {
    if (!grid) return 0;
    const fx = Math.min(Math.max((x - grid.x0) / grid.cell, 0), grid.nx - 1.001), fz = Math.min(Math.max((z - grid.z0) / grid.cell, 0), grid.nz - 1.001);
    const ix = fx | 0, iz = fz | 0, tx = fx - ix, tz = fz - iz, i = iz * grid.nx + ix, h = grid.h;
    return (h[i] + (h[i + 1] - h[i]) * tx) * (1 - tz) + (h[i + grid.nx] + (h[i + grid.nx + 1] - h[i + grid.nx]) * tx) * tz;
  }
  // surface code of the nearest terrain cell, and how steep it is there (normal's y)
  function surfaceAt(x, z) {
    if (!grid) return [-1, 1];
    const ix = Math.round((x - grid.x0) / grid.cell), iz = Math.round((z - grid.z0) / grid.cell);
    if (ix < 1 || iz < 1 || ix >= grid.nx - 1 || iz >= grid.nz - 1) return [-1, 1];
    return [grid.sf[iz * grid.nx + ix], grid.ny[iz * grid.nx + ix]];
  }

  function buildTerrain(info, bytes) {
    const nx = info.grid.nx, nz = info.grid.nz, n = nx * nz, cell = info.grid.cell, x0 = info.grid.x0, z0 = info.grid.z0;
    const dv = new DataView(bytes), h = new Float32Array(n), sf = new Uint8Array(bytes, n * 2, n).slice(), nyA = new Float32Array(n);
    for (let i = 0; i < n; i++) h[i] = dv.getInt16(i * 2, true) / 100;
    grid = { x0, z0, cell, nx, nz, h, sf, ny: nyA };
    const d = new Float32Array(n * VF), mid = matId(mats().ground);
    const noise = (x, z) => { const s = Math.sin(x * 12.9898 + z * 78.233) * 43758.5453; return s - Math.floor(s); };
    for (let iz = 0; iz < nz; iz++) for (let ix = 0; ix < nx; ix++) {
      const i = iz * nx + ix, x = x0 + ix * cell, z = z0 + iz * cell;
      const hl = h[iz * nx + Math.max(0, ix - 1)], hr = h[iz * nx + Math.min(nx - 1, ix + 1)], hd = h[Math.max(0, iz - 1) * nx + ix], hu = h[Math.min(nz - 1, iz + 1) * nx + ix];
      let nxv = hl - hr, nyv = 2 * cell, nzv = hd - hu; const l = Math.hypot(nxv, nyv, nzv); nxv /= l; nyv /= l; nzv /= l;
      nyA[i] = nyv;
      let c = SURF[sf[i]] || SURF[3];
      if (sf[i] === 3) {      // grass: drier and browner up the hills, darker in the hollows
        const dry = Math.min(1, Math.max(0, (h[i] - 25) / 70)), k = 0.9 + 0.2 * noise(Math.floor(x / 9), Math.floor(z / 9));
        c = [(0.36 + 0.2 * dry) * k, (0.5 + 0.02 * dry) * k, (0.24 + 0.02 * dry) * k];
      }
      // what the shader paints here: how much is grass, how much bare rock
      const rock = sf[i] === 0 || sf[i] === 6 ? 0 : Math.min(1, Math.max(0, (0.8 - nyv) / 0.12)) + (sf[i] === 5 ? 1 : 0);
      const grass = sf[i] === 3 ? 1 : 0;
      if (nyv < 0.72 && sf[i] !== 0 && sf[i] !== 6) c = [0.56, 0.52, 0.46];   // steep: bare rock
      const o = i * VF;
      d[o] = x; d[o + 1] = h[i]; d[o + 2] = z; d[o + 3] = nxv; d[o + 4] = nyv; d[o + 5] = nzv;
      d[o + 6] = c[0]; d[o + 7] = c[1]; d[o + 8] = c[2]; d[o + 9] = 1;
      d[o + 10] = grass; d[o + 11] = Math.min(1, rock); d[o + 12] = -K.terrain; d[o + 13] = mid;
    }
    const idx = new Uint32Array((nx - 1) * (nz - 1) * 6);
    let k = 0;
    for (let iz = 0; iz + 1 < nz; iz++) for (let ix = 0; ix + 1 < nx; ix++) {
      const a = iz * nx + ix, b = a + 1, c = a + nx, e = c + 1;
      idx[k++] = a; idx[k++] = c; idx[k++] = b; idx[k++] = b; idx[k++] = c; idx[k++] = e;
    }
    return gpu(d, idx);
  }

  // ---------------------------------------------------------------- roads
  // banking height x metres up from its foot, eased in over the first 2 m (same as the server's OvalTrack.BankHeight)
  const bankH = (x, tan) => x < 2 ? tan * x * x / 4 : tan * (x - 1);
  const ROAD = { coast: [0.23, 0.23, 0.24], mountain: [0.25, 0.25, 0.26], town: [0.47, 0.42, 0.37], gravel: [0.6, 0.54, 0.43], oval: [0.2, 0.2, 0.21],
    jp_avenue: [0.22, 0.22, 0.23], jp_street: [0.24, 0.24, 0.25], jp_lane: [0.27, 0.27, 0.28], expressway: [0.21, 0.21, 0.22], touge: [0.23, 0.23, 0.24], jp_rural: [0.25, 0.25, 0.26],
    ru_prospekt: [0.2, 0.2, 0.21], ru_street: [0.7, 0.7, 0.72], ru_country: [0.76, 0.76, 0.78], ru_village: [0.8, 0.8, 0.82] };
  const ROAD_KIND = { coast: K.asphalt, mountain: K.asphalt, town: K.cobble, gravel: K.gravel, oval: K.race, ru_street: K.concrete, ru_country: K.concrete, ru_village: K.concrete };
  // Japanese roads: what is painted where (u across the road, metres from the centre line)
  const WHITE = [0.88, 0.88, 0.85, 1], YELLOW = [0.92, 0.66, 0.1, 1], GREEN = [0.16, 0.42, 0.26, 1];
  function jpMarkings(r, i, n, half, line, degreeOf) {
    const t = r.type;
    if (t.startsWith('ru_')) {
      // Russian lines are white: a double solid centre line on the avenue, dashed lane lines; worn and half hidden under
      // the packed snow elsewhere (dashes only every other stretch), none on the village street
      const dash = (i >> 1) % 3 !== 2, worn = WHITE.map((v, k) => k < 3 ? v * 0.92 : v);
      if (t === 'ru_prospekt') {
        line(-0.25, -0.12, WHITE); line(0.12, 0.25, WHITE);
        if (dash) { line(-half / 2 - 0.07, -half / 2 + 0.07, WHITE); line(half / 2 - 0.07, half / 2 + 0.07, WHITE); }
      } else if (t === 'ru_street' || t === 'ru_country') { if (dash && (i >> 3) % 2 === 0) line(-0.06, 0.06, worn); }
      return;
    }
    if (!t.startsWith('jp_') && t !== 'expressway' && t !== 'touge') return;
    const dash = (i >> 1) % 3 !== 2;                       // 4 m painted, 2 m gap
    if (t === 'jp_avenue') {
      line(-0.25, -0.1, YELLOW); line(0.1, 0.25, YELLOW);          // double solid centre line: no crossing
      if (dash) { line(-half / 2 - 0.07, -half / 2 + 0.07, WHITE); line(half / 2 - 0.07, half / 2 + 0.07, WHITE); }
      line(-half + 0.25, -half + 0.4, WHITE); line(half - 0.4, half - 0.25, WHITE);
    } else if (t === 'jp_street' || t === 'jp_rural') {
      if (dash) line(-0.07, 0.07, WHITE);
      line(-half + 0.25, -half + 0.4, WHITE); line(half - 0.4, half - 0.25, WHITE);
    } else if (t === 'jp_lane') {
      // no centre line in a narrow lane; edge lines with a green-painted walkway outside them
      line(-half + 0.55, -half + 0.67, WHITE); line(half - 0.67, half - 0.55, WHITE);
      line(-half + 0.02, -half + 0.55, GREEN); line(half - 0.55, half - 0.02, GREEN);
    } else if (t === 'expressway') {
      line(-0.9, -0.75, WHITE); line(0.75, 0.9, WHITE);
      if (dash) { line(-half / 2 - 0.08, -half / 2 + 0.08, WHITE); line(half / 2 - 0.08, half / 2 + 0.08, WHITE); }
      line(-half + 0.5, -half + 0.68, WHITE); line(half - 0.68, half - 0.5, WHITE);
    } else if (t === 'touge') {
      line(-0.08, 0.08, YELLOW);                                    // yellow centre: no overtaking on the pass
      line(-half + 0.25, -half + 0.4, WHITE); line(half - 0.4, half - 0.25, WHITE);
    }
  }
  function buildRoads(info, m) {
    const mm = mats();
    for (const r of info.roads) {
      const pts = [], n = r.p.length / 3;
      for (let i = 0; i < n; i++) pts.push([r.p[i * 3], r.p[i * 3 + 1], r.p[i * 3 + 2]]);
      const col = ROAD[r.type] || ROAD.coast, half = r.w / 2;
      // the seafront and the climb out of town are asphalted
      const asphaltTown = r.type === 'town' && (r.id.startsWith('lungomare') || r.id.startsWith('salita'));
      const lanes = asphaltTown ? [0.24, 0.24, 0.25] : col;
      const kind = asphaltTown ? K.asphalt : ROAD_KIND[r.type] || K.asphalt;
      const frame = i => {
        const a = pts[Math.max(0, i - 1)], b = pts[Math.min(n - 1, i + 1)];
        let dx = b[0] - a[0], dz = b[2] - a[2]; const l = Math.hypot(dx, dz) || 1; dx /= l; dz /= l;
        return [dz, -dx];
      };
      // distance along the road, for the surface pattern
      const along = [0];
      for (let i = 1; i < n; i++) along.push(along[i - 1] + Math.hypot(pts[i][0] - pts[i - 1][0], pts[i][2] - pts[i - 1][2]));
      // the surface the server measured on the physics ground: 5 heights across the road at every point
      const surf = (i, u) => {
        if (!r.hs) return r.bank ? bankH(Math.min(u, half) + half, Math.tan(r.bank[i])) : pts[i][1];
        const f = Math.min(Math.max((u / half + 1) * 2, 0), 4), k = Math.min(3, f | 0), t = f - k, o = i * 5;
        return r.hs[o + k] + (r.hs[o + k + 1] - r.hs[o + k]) * t;
      };
      const at = (i, u, lift) => {
        const p = pts[i], rt = frame(i);
        const y = Math.abs(u) <= half ? surf(i, u) : (r.bank ? bankH(Math.min(u, half) + half, Math.tan(r.bank[i])) : surf(i, Math.sign(u) * half));
        return [p[0] + rt[0] * u, y + lift, p[2] + rt[1] * u];
      };
      for (let i = 0; i + 1 < n; i++) {
        const lift = 0.03;
        m.set(kind, kind === K.cobble ? mm.cobble : mm.asphalt);
        for (let k = 0; k < 4; k++) {
          const u0 = -half + k * half / 2, u1 = u0 + half / 2;
          m.quad(at(i, u0, lift), at(i + 1, u0, lift), at(i + 1, u1, lift), at(i, u1, lift), lanes,
            [[u0, along[i]], [u0, along[i + 1]], [u1, along[i + 1]], [u1, along[i]]]);
        }
        // markings: road paint, a little worn and glassy
        m.set(K.paint, mm.paint);
        if (r.type === 'coast' || r.type === 'mountain') {
          const white = [0.86, 0.86, 0.82, 1];
          for (const s of [-1, 1]) m.quad(at(i, s * (half - 0.35), lift + 0.008), at(i + 1, s * (half - 0.35), lift + 0.008), at(i + 1, s * (half - 0.2), lift + 0.008), at(i, s * (half - 0.2), lift + 0.008), white, [[0, along[i]], [0, along[i + 1]], [1, along[i + 1]], [1, along[i]]]);
          if (i % 4 < 2) m.quad(at(i, -0.08, lift + 0.008), at(i + 1, -0.08, lift + 0.008), at(i + 1, 0.08, lift + 0.008), at(i, 0.08, lift + 0.008), white, [[0, along[i]], [0, along[i + 1]], [1, along[i + 1]], [1, along[i]]]);
        }
        // Japanese roads: lines by road type, and where a street meets a crossing, a ladder crosswalk and a stop line
        {
          const line = (u0, u1, col) => m.quad(at(i, u0, lift + 0.008), at(i + 1, u0, lift + 0.008), at(i + 1, u1, lift + 0.008), at(i, u1, lift + 0.008), col, [[0, along[i]], [0, along[i + 1]], [1, along[i + 1]], [1, along[i]]]);
          jpMarkings(r, i, n, half, line);
          if ((r.type === 'jp_avenue' || r.type === 'jp_street') && info.degree) {
            for (const end of [0, 1]) {
              const nd = end === 0 ? r.a : r.b;
              if (nd < 0 || info.degree[nd] < 3) continue;
              const k = end === 0 ? i : n - 2 - i;               // samples from this end
              if (k >= 2 && k <= 3) for (let u = -half + 0.6; u < half - 0.6; u += 0.9) line(u, u + 0.45, WHITE);
              // the stop line across the lane that arrives here (traffic keeps left, so the approach is on the left)
              if (k === 5) { if (end === 1) line(info.left ? -half + 0.3 : 0.15, info.left ? -0.15 : half - 0.3, WHITE); else line(info.left ? 0.15 : -half + 0.3, info.left ? half - 0.3 : -0.15, WHITE); }
            }
          }
        }
        if (r.type === 'jp_avenue' || r.type === 'jp_street') {   // kerbs and pavements, a yellow tactile strip along them
          m.set(K.stone, mm.stone, 0);
          for (const s of [-1, 1]) {
            const a0 = at(i, s * half, 0.03), a1 = at(i + 1, s * half, 0.03), b0 = at(i, s * (half + 1.3), 0.16), b1 = at(i + 1, s * (half + 1.3), 0.16);
            m.quad(a0, a1, [a1[0], a1[1] + 0.13, a1[2]], [a0[0], a0[1] + 0.13, a0[2]], [0.7, 0.7, 0.68, 1]);
            m.set(K.concrete, mm.concrete);
            m.quad([a0[0], a0[1] + 0.13, a0[2]], [a1[0], a1[1] + 0.13, a1[2]], b1, b0, [0.6, 0.6, 0.58, 1], [[0, along[i]], [0, along[i + 1]], [1.3, along[i + 1]], [1.3, along[i]]]);
            const t0 = at(i, s * (half + 0.75), 0.165), t1 = at(i + 1, s * (half + 0.75), 0.165), t2 = at(i + 1, s * (half + 1.05), 0.165), t3 = at(i, s * (half + 1.05), 0.165);
            m.set(K.paint, mm.paint); m.quad(t0, t1, t2, t3, [0.9, 0.72, 0.12, 1], [[0, 0], [0, 1], [1, 1], [1, 0]]);
            m.set(K.stone, mm.stone, 0);
          }
        }
        if (r.type === 'town') {   // kerb stones and pavements
          m.set(K.stone, mm.stone, 0);
          const kerb = [0.72, 0.7, 0.66, 1];
          for (const s of [-1, 1]) {
            const a0 = at(i, s * half, 0.03), a1 = at(i + 1, s * half, 0.03), b0 = at(i, s * (half + 1.3), 0.16), b1 = at(i + 1, s * (half + 1.3), 0.16);
            m.quad(a0, a1, [a1[0], a1[1] + 0.13, a1[2]], [a0[0], a0[1] + 0.13, a0[2]], kerb);
            m.set(K.concrete, mm.concrete);
            m.quad([a0[0], a0[1] + 0.13, a0[2]], [a1[0], a1[1] + 0.13, a1[2]], b1, b0, [0.66, 0.62, 0.56, 1], [[0, along[i]], [0, along[i + 1]], [1.3, along[i + 1]], [1.3, along[i]]]);
            m.set(K.stone, mm.stone, 0);
          }
        }
        if (r.type === 'oval') {
          const yellow = [0.95, 0.8, 0.1, 1], white = [0.92, 0.92, 0.9, 1];
          m.quad(at(i, -half + 0.1, lift + 0.01), at(i + 1, -half + 0.1, lift + 0.01), at(i + 1, -half + 0.45, lift + 0.01), at(i, -half + 0.45, lift + 0.01), yellow, [[0, along[i]], [0, along[i + 1]], [1, along[i + 1]], [1, along[i]]]);
          m.quad(at(i, half - 0.6, lift + 0.01), at(i + 1, half - 0.6, lift + 0.01), at(i + 1, half - 0.35, lift + 0.01), at(i, half - 0.35, lift + 0.01), white, [[0, along[i]], [0, along[i + 1]], [1, along[i + 1]], [1, along[i]]]);
        }
        // bridge: a deck under the road and piers down to the ground or the sea bed
        if (r.f && r.f[i] === 1 && r.f[i + 1] === 1) {
          m.set(K.concrete, mm.concrete);
          const deck = [0.7, 0.68, 0.63, 1];
          const a0 = at(i, -half - 0.6, -0.9), a1 = at(i + 1, -half - 0.6, -0.9), b0 = at(i, half + 0.6, -0.9), b1 = at(i + 1, half + 0.6, -0.9);
          m.quad(a0, b0, b1, a1, shade(deck, 0.7));
          m.quad(at(i, -half - 0.6, -0.9), at(i + 1, -half - 0.6, -0.9), at(i + 1, -half - 0.6, 0.04), at(i, -half - 0.6, 0.04), deck);
          m.quad(at(i, half + 0.6, 0.04), at(i + 1, half + 0.6, 0.04), at(i + 1, half + 0.6, -0.9), at(i, half + 0.6, -0.9), deck);
          if (i % 9 === 0) {
            const p = pts[i], ground = Math.min(r.n[i], 0) - 2;
            if (p[1] - ground > 3) { m.set(K.stone, mm.stone, ground); box(m, p[0], ground, p[2], 1.6, p[1] - 0.9 - ground, 1.6, 0, [0.72, 0.7, 0.64, 1]); }
          }
        }
        // tunnel: walls, vault and lights; the hill above is the untouched terrain
        if (r.f && r.f[i] === 2 && r.f[i + 1] === 2) {
          m.set(K.concrete, mm.concrete);
          const wall = [0.42, 0.41, 0.39, 1], rad = half + 1.3;
          for (let k = 0; k < 8; k++) {
            const t0 = Math.PI * k / 8, t1 = Math.PI * (k + 1) / 8;
            const q = (j, t) => { const c = at(j, -Math.cos(t) * rad, 0); c[1] = pts[j][1] + 2.4 + Math.sin(t) * 3.6; return c; };
            m.quad(q(i, t0), q(i, t1), q(i + 1, t1), q(i + 1, t0), k === 3 || k === 4 ? [0.3, 0.3, 0.29, 1] : wall);
          }
          for (const s of [-1, 1]) {
            const w0 = at(i, s * rad, 0), w1 = at(i + 1, s * rad, 0);
            m.quad([w0[0], w0[1] - 0.2, w0[2]], [w1[0], w1[1] - 0.2, w1[2]], [w1[0], pts[i + 1][1] + 2.4, w1[2]], [w0[0], pts[i][1] + 2.4, w0[2]], wall);
          }
          if (i % 6 === 0) { const c = at(i, 0, 0); tunnelLights.push([c[0], pts[i][1] + 5.75, c[2]]); }
          // portal faces where the tunnel starts or ends
          if (r.f[i - 1] !== 2 || r.f[i + 2] !== 2) {
            m.set(K.stone, mm.stone, pts[i][1]);
            const c = at(i, 0, 0), rt = frame(i);
            box(m, c[0], pts[i][1] - 0.3, c[2], 2 * rad + 4, 7.6, 1.2, Math.atan2(rt[1], -rt[0]) + Math.PI / 2, [0.62, 0.58, 0.5, 1]);
          }
        }
      }
      if (r.type === 'oval') buildStartLine(r, m, at);
    }
  }
  let tunnelLights = [];
  function buildStartLine(r, m, at) {
    // checkered finish line across the track at the first point
    m.set(K.paint, mats().paint);
    const half = r.w / 2, rows = 2, cols = Math.round(r.w / 0.6);
    for (let a = 0; a < rows; a++) for (let b = 0; b < cols; b++) {
      const u0 = -half + b * r.w / cols, u1 = u0 + r.w / cols, s0 = a * 0.3, s1 = s0 + 0.3;
      const P = (s, u) => { const p = at(0, u, 0.05); const q = at(1, u, 0.05); const t = s / 2; return [p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t, p[2] + (q[2] - p[2]) * t]; };
      m.quad(P(s0, u0), P(s1, u0), P(s1, u1), P(s0, u1), (a + b) % 2 ? [0.05, 0.05, 0.05, 1] : [0.95, 0.95, 0.95, 1], [[0, 0], [0, 1], [1, 1], [1, 0]]);
    }
  }

  // ---------------------------------------------------------------- trees
  // A clump of leaves: a jittered sphere (icosahedron, split once) with normals pointing out from its middle, so the
  // light wraps softly round it; darker underneath and inside, lighter where the sun catches the top.
  const ICO = (() => {
    const t = (1 + Math.sqrt(5)) / 2;
    let v = [[-1, t, 0], [1, t, 0], [-1, -t, 0], [1, -t, 0], [0, -1, t], [0, 1, t], [0, -1, -t], [0, 1, -t], [t, 0, -1], [t, 0, 1], [-t, 0, -1], [-t, 0, 1]].map(p => { const l = Math.hypot(...p); return p.map(x => x / l); });
    let f = [[0, 11, 5], [0, 5, 1], [0, 1, 7], [0, 7, 10], [0, 10, 11], [1, 5, 9], [5, 11, 4], [11, 10, 2], [10, 7, 6], [7, 1, 8], [3, 9, 4], [3, 4, 2], [3, 2, 6], [3, 6, 8], [3, 8, 9], [4, 9, 5], [2, 4, 11], [6, 2, 10], [8, 6, 7], [9, 8, 1]];
    const mid = new Map(), m = (a, b) => { const k = Math.min(a, b) + '_' + Math.max(a, b); if (mid.has(k)) return mid.get(k); const p = v[a].map((x, i) => x + v[b][i]); const l = Math.hypot(...p); v.push(p.map(x => x / l)); mid.set(k, v.length - 1); return v.length - 1; };
    const f2 = [];
    for (const [a, b, c] of f) { const ab = m(a, b), bc = m(b, c), ca = m(c, a); f2.push([a, ab, ca], [b, bc, ab], [c, ca, bc], [ab, bc, ca]); }
    return { v, f: f2 };
  })();
  function leaves(m, cx, cy, cz, rx, ry, rz, col, seed) {
    const pts = ICO.v.map((p, i) => {
      const j = 0.78 + 0.4 * rnd(seed * 31 + i);
      return [cx + p[0] * rx * j, cy + p[1] * ry * j, cz + p[2] * rz * j];
    });
    const cAt = (p, i) => {
      const up = (p[1] - cy) / ry, k = (0.62 + 0.3 * (up * 0.5 + 0.5)) * (0.85 + 0.3 * rnd(seed * 7 + i));
      return [col[0] * k, col[1] * k, col[2] * k, 1];
    };
    const nAt = p => { const d = [(p[0] - cx) / rx, (p[1] - cy) / ry, (p[2] - cz) / rz]; const l = Math.hypot(...d) || 1; return d.map(x => x / l); };
    // the clump's vertices once, shared by its triangles
    const ids = pts.map((p, i) => m.v(p, nAt(p), cAt(p, i), p[0], p[1]));
    for (const [a, b, c] of ICO.f) m.i3(ids[a], ids[b], ids[c]);
  }
  // a tapering limb from a to b with smooth round sides
  function limb(m, a, b, r0, r1, col, seg) {
    seg = seg || 6;
    const d = [b[0] - a[0], b[1] - a[1], b[2] - a[2]], l = Math.hypot(...d), ax = d.map(x => x / l);
    let u = Math.abs(ax[1]) < 0.9 ? [ax[2], 0, -ax[0]] : [1, 0, 0]; const ul = Math.hypot(...u); u = u.map(x => x / ul);
    const v = [ax[1] * u[2] - ax[2] * u[1], ax[2] * u[0] - ax[0] * u[2], ax[0] * u[1] - ax[1] * u[0]];
    for (let i = 0; i < seg; i++) {
      const t0 = i / seg * Math.PI * 2, t1 = (i + 1) / seg * Math.PI * 2;
      const n0 = [u[0] * Math.cos(t0) + v[0] * Math.sin(t0), u[1] * Math.cos(t0) + v[1] * Math.sin(t0), u[2] * Math.cos(t0) + v[2] * Math.sin(t0)];
      const n1 = [u[0] * Math.cos(t1) + v[0] * Math.sin(t1), u[1] * Math.cos(t1) + v[1] * Math.sin(t1), u[2] * Math.cos(t1) + v[2] * Math.sin(t1)];
      const p00 = a.map((x, k) => x + n0[k] * r0), p01 = a.map((x, k) => x + n1[k] * r0), p10 = b.map((x, k) => x + n0[k] * r1), p11 = b.map((x, k) => x + n1[k] * r1);
      m.triN(p00, p01, p11, n0, n1, n1, col); m.triN(p00, p11, p10, n0, n1, n0, col);
    }
  }
  function tree(m, p, kind) {
    const mm = mats(), s = (p.x * 13.1 + p.z * 7.7) | 0, R = i => rnd(s + i);
    const barkCol = kind === 'olive' ? [0.36, 0.33, 0.28, 1] : kind === 'cypress' ? [0.32, 0.24, 0.17, 1] : [0.42, 0.3, 0.22, 1];
    const c = p.c;
    if (kind === 'pine') {
      // a stone pine: a bare leaning trunk forking high up into an umbrella of flat clumps
      const top = [p.x + (R(1) - 0.5) * 1.6, p.y + p.h - 1.0, p.z + (R(2) - 0.5) * 1.6];
      m.set(K.bark, mm.bark); limb(m, [p.x, p.y - 0.3, p.z], top, 0.28, 0.17, barkCol, 7);
      const rr = 2.6 + (p.v & 3) * 0.5;
      for (let k = 0; k < 4; k++) {
        const a = k / 4 * Math.PI * 2 + R(3) * 2, end = [top[0] + Math.cos(a) * rr * 0.55, top[1] + 0.6 + R(k + 4) * 0.5, top[2] + Math.sin(a) * rr * 0.55];
        limb(m, top, end, 0.12, 0.06, barkCol, 5);
      }
      m.set(K.leaves, mm.leaves);
      leaves(m, top[0], top[1] + 1.0, top[2], rr * 0.75, 0.75, rr * 0.75, c, s);
      for (let k = 0; k < 5; k++) {
        const a = k / 5 * Math.PI * 2 + R(9), d = rr * (0.45 + R(k + 10) * 0.25);
        leaves(m, top[0] + Math.cos(a) * d, top[1] + 0.8 + R(k + 20) * 0.5, top[2] + Math.sin(a) * d, rr * 0.45, 0.55, rr * 0.45, c, s + k + 1);
      }
    } else if (kind === 'cedar') {
      // a Japanese cedar: a tall straight trunk, a narrow dark crown in tiers to a point
      m.set(K.bark, mm.bark); limb(m, [p.x, p.y - 0.3, p.z], [p.x, p.y + p.h * 0.55, p.z], 0.3, 0.16, [0.4, 0.26, 0.18, 1], 7);
      m.set(K.leaves, mm.leaves);
      const tiers = 3;
      for (let k = 0; k < tiers; k++) {
        const f = (k + 0.5) / tiers, r = 1.9 * (1 - f * 0.8) + 0.2;
        leaves(m, p.x + (R(k) - 0.5) * 0.3, p.y + p.h * (0.3 + 0.66 * f), p.z + (R(k + 7) - 0.5) * 0.3, r, p.h * 0.12, r, c, s + k);
      }
    } else if (kind === 'maple') {
      // a Japanese maple: a short trunk branching low, a wide airy crown in red or orange
      m.set(K.bark, mm.bark);
      const fork = [p.x + (R(1) - 0.5) * 0.4, p.y + p.h * 0.35, p.z + (R(2) - 0.5) * 0.4];
      limb(m, [p.x, p.y - 0.2, p.z], fork, 0.18, 0.13, [0.32, 0.25, 0.2, 1], 6);
      m.set(K.leaves, mm.leaves);
      for (let k = 0; k < 4; k++) {
        const a = k / 4 * Math.PI * 2 + R(5) * 3, d = 1.2 + R(k + 3) * 0.6;
        limb(m, fork, [fork[0] + Math.cos(a) * d, fork[1] + 0.9, fork[2] + Math.sin(a) * d], 0.07, 0.04, [0.32, 0.25, 0.2, 1], 4);
        leaves(m, fork[0] + Math.cos(a) * d * 1.1, fork[1] + 1.4 + R(k + 9) * 0.6, fork[2] + Math.sin(a) * d * 1.1, 1.5, 0.9, 1.5, c, s + k);
      }
      leaves(m, fork[0], fork[1] + 2.0, fork[2], 1.4, 1.0, 1.4, c, s + 9);
    } else if (kind === 'birch') {
      // a birch: a slim white trunk with black marks, thin branches, a light open crown (bare in winter: twiggy, dusted with snow)
      m.set(K.bark, mm.bark);
      limb(m, [p.x, p.y - 0.2, p.z], [p.x + (R(1) - 0.5) * 0.4, p.y + p.h * 0.8, p.z + (R(2) - 0.5) * 0.4], 0.14, 0.05, [0.9, 0.89, 0.85, 1], 6);
      for (let k = 0; k < 5; k++) { const y = p.y + 1 + k * p.h * 0.13; m.tri([p.x - 0.15, y, p.z], [p.x + 0.15, y, p.z], [p.x, y + 0.06, p.z + 0.15], [0.08, 0.08, 0.08, 1]); }
      m.set(K.leaves, mm.leaves);
      for (let k = 0; k < 4; k++) {
        const a = k / 4 * Math.PI * 2 + R(4) * 2, d = 0.9 + R(k + 5) * 0.6, y = p.y + p.h * (0.55 + 0.1 * k);
        leaves(m, p.x + Math.cos(a) * d, y, p.z + Math.sin(a) * d, 1.3, 1.1, 1.3, [0.66, 0.63, 0.6, 1], s + k);   // bare twigs, rimed with frost
      }
      leaves(m, p.x, p.y + p.h * 0.92, p.z, 1.0, 1.0, 1.0, [0.86, 0.87, 0.9, 1], s + 9);
    } else if (kind === 'spruce') {
      // a spruce: a straight trunk, tiers of dark green narrowing to a point, snow lying on each tier
      m.set(K.bark, mm.bark); limb(m, [p.x, p.y - 0.3, p.z], [p.x, p.y + p.h * 0.5, p.z], 0.22, 0.12, [0.32, 0.22, 0.16, 1], 6);
      m.set(K.leaves, mm.leaves);
      const tiers = 5;
      for (let k = 0; k < tiers; k++) {
        const f = (k + 0.5) / tiers, r = 2.4 * (1 - f * 0.85) + 0.2, y = p.y + p.h * (0.15 + 0.8 * f);
        leaves(m, p.x, y, p.z, r, p.h * 0.1, r, c, s + k);
        leaves(m, p.x, y + p.h * 0.06, p.z, r * 0.8, p.h * 0.04, r * 0.8, [0.9, 0.91, 0.94, 1], s + k + 20);   // snow on the tier
      }
    } else if (kind === 'cypress') {
      // an Italian cypress: a tall dark green column of clumps narrowing to a point
      m.set(K.bark, mm.bark); limb(m, [p.x, p.y - 0.2, p.z], [p.x, p.y + 1.4, p.z], 0.17, 0.13, barkCol, 5);
      m.set(K.leaves, mm.leaves);
      const H = p.h, n = 4;
      for (let k = 0; k < n; k++) {
        const f = (k + 0.5) / n, r = 0.95 * (1 - f * 0.75);
        leaves(m, p.x + (R(k) - 0.5) * 0.15, p.y + 0.6 + f * H * 0.88, p.z + (R(k + 5) - 0.5) * 0.15, r, H * 0.2, r, c, s + k);
      }
    } else {
      // an olive: a short twisted trunk and a loose, silvery crown
      m.set(K.bark, mm.bark);
      const mid = [p.x + (R(1) - 0.5) * 0.5, p.y + p.h * 0.28, p.z + (R(2) - 0.5) * 0.5], fork = [mid[0] + (R(3) - 0.5) * 0.6, p.y + p.h * 0.45, mid[2] + (R(4) - 0.5) * 0.6];
      limb(m, [p.x, p.y - 0.2, p.z], mid, 0.26, 0.2, barkCol, 6); limb(m, mid, fork, 0.2, 0.14, barkCol, 6);
      m.set(K.leaves, mm.leaves);
      for (let k = 0; k < 4; k++) {
        const a = k / 4 * Math.PI * 2 + R(8) * 3, d = 0.8 + R(k + 12) * 0.5;
        limb(m, fork, [fork[0] + Math.cos(a) * d, fork[1] + 0.5 + R(k) * 0.4, fork[2] + Math.sin(a) * d], 0.09, 0.05, barkCol, 4);
        leaves(m, fork[0] + Math.cos(a) * d * 1.2, fork[1] + 0.9 + R(k + 30) * 0.6, fork[2] + Math.sin(a) * d * 1.2, 1.1, 0.8, 1.1, c, s + k);
      }
    }
  }

  // ---------------------------------------------------------------- buildings, trees, track furniture
  function buildProps(info, m, glow) {
    const mm = mats();
    const dark = [0.12, 0.13, 0.15, 1], shutter = [0.22, 0.38, 0.26, 1], frame = [0.92, 0.9, 0.84, 1], sill = [0.78, 0.75, 0.68, 1];
    for (const p of info.props) {
      const c = [p.c[0], p.c[1], p.c[2], 1], c2 = [p.c2[0], p.c2[1], p.c2[2], 1];
      const cs = Math.cos(p.yaw), sn = Math.sin(p.yaw);
      const L = (lx, ly, lz) => [p.x + lx * cs + lz * sn, p.y + ly, p.z - lx * sn + lz * cs];
      m.set(K.none, null, p.y);
      if (ruProp(p, m, glow, mm, L, c, c2)) continue;
      if (jpProp(p, m, glow, mm, L, c, c2)) continue;
      switch (p.k) {
        case 'house': {
          const floors = Math.max(1, p.v & 7), wallH = p.h;
          const flat = (Math.abs(p.x * 7 + p.z * 3) | 0) % 5 === 0;
          // rendered walls over a stone plinth, a moulded cornice under the eaves
          m.set(K.plaster, mm.plaster, p.y);
          box(m, p.x, p.y, p.z, p.w, wallH, p.d, p.yaw, c);
          m.set(K.stone, mm.stone, p.y);
          box(m, p.x, p.y - 0.3, p.z, p.w + 0.08, 1.0, p.d + 0.08, p.yaw, shade(c, 0.62));
          box(m, p.x, p.y + wallH - 0.28, p.z, p.w + 0.22, 0.28, p.d + 0.22, p.yaw, sill);
          if (flat) { m.set(K.stone, mm.stone, p.y + wallH); box(m, p.x, p.y + wallH, p.z, p.w, 0.5, p.d, p.yaw, shade(c, 0.92)); }
          else {
            // gable roof along the frontage, terracotta tiles, with a ridge of capping tiles
            m.set(K.roof, mm.roof, p.y + wallH);
            const hw = p.w / 2 + 0.35, hd = p.d / 2 + 0.35, ridge = Math.min(p.w, p.d) * 0.28;
            const a = L(-hw, wallH, -hd), b = L(hw, wallH, -hd), e = L(hw, wallH, hd), f = L(-hw, wallH, hd), r0 = L(0, wallH + ridge, -hd), r1 = L(0, wallH + ridge, hd);
            m.quad(a, r0, r1, f, c2); m.quad(r0, b, e, r1, shade(c2, 0.92));
            m.set(K.plaster, mm.plaster, p.y); m.tri(a, b, r0, c); m.tri(e, f, r1, c);
            m.set(K.roof, mm.roof, p.y + wallH);
            const rc = L(0, wallH + ridge, 0);
            box(m, rc[0], rc[1] - 0.05, rc[2], 0.32, 0.16, p.d + 0.7, p.yaw, shade(c2, 0.8));
          }
          // a downpipe at two corners
          m.set(K.metal, mm.metal);
          for (const sx of [-1, 1]) { const q = L(sx * (p.w / 2 + 0.06), 0, p.d / 2 - 0.1); cyl(m, q[0], p.y, q[2], 0.05, wallH, 6, [0.55, 0.42, 0.3, 1]); }
          // windows with frames, glass and green shutters on the two long sides, sills, balconies on the upper floors, a door
          const ground = p.y + (wallH - floors * 3.1);
          for (const side of [-1, 1]) {
            const x = side * (p.w / 2 + 0.03);
            const n = Math.max(1, Math.floor(p.d / 3.2));
            for (let f = 0; f < floors; f++) for (let k = 0; k < n; k++) {
              const z = -p.d / 2 + (k + 0.5) * p.d / n, y0 = ground - p.y + f * 3.1 + 1.0;
              if (f === 0 && k === (n >> 1)) {
                // the front door: a dark wooden door in a stone surround
                m.set(K.stone, mm.stone, p.y);
                m.quad(L(x, y0 - 1, z - 0.75), L(x, y0 - 1, z + 0.75), L(x, y0 + 1.35, z + 0.75), L(x, y0 + 1.35, z - 0.75), sill);
                m.set(K.none, mm.wood);
                const xi = x + side * 0.012;
                m.quad(L(xi, y0 - 1, z - 0.6), L(xi, y0 - 1, z + 0.6), L(xi, y0 + 1.2, z + 0.6), L(xi, y0 + 1.2, z - 0.6), [0.32, 0.2, 0.12, 1]);
                continue;
              }
              // glass set back in its frame (reflects the sky), the frame and its cross bars, the sill under it
              m.set(K.glass, mm.glass);
              m.quad(L(x - side * 0.04, y0, z - 0.45), L(x - side * 0.04, y0, z + 0.45), L(x - side * 0.04, y0 + 1.35, z + 0.45), L(x - side * 0.04, y0 + 1.35, z - 0.45), [0.05, 0.06, 0.07, 1]);
              m.set(K.none, mm.paint);
              const fr = (a0, a1, b0, b1) => m.quad(L(x + side * 0.005, a0, b0), L(x + side * 0.005, a0, b1), L(x + side * 0.005, a1, b1), L(x + side * 0.005, a1, b0), frame);
              fr(y0 - 0.02, y0 + 0.05, z - 0.47, z + 0.47); fr(y0 + 1.3, y0 + 1.37, z - 0.47, z + 0.47); fr(y0, y0 + 1.35, z - 0.47, z - 0.4); fr(y0, y0 + 1.35, z + 0.4, z + 0.47);
              fr(y0, y0 + 1.35, z - 0.025, z + 0.025); fr(y0 + 0.86, y0 + 0.91, z - 0.42, z + 0.42);
              m.set(K.stone, mm.stone, p.y);
              const sl = L(x + side * 0.07, y0 - 0.12, z); box(m, sl[0], sl[1], sl[2], 0.14, 0.08, 1.1, p.yaw, sill);
              // louvred shutters: the slats are painted by the shader (a box each would be millions of triangles over the town)
              m.set(K.louvre, mm.wood, p.y + y0);
              const sx = side * 0.02;
              m.quad(L(x + sx, y0, z - 0.95), L(x + sx, y0, z - 0.48), L(x + sx, y0 + 1.35, z - 0.48), L(x + sx, y0 + 1.35, z - 0.95), shutter);
              m.quad(L(x + sx, y0, z + 0.48), L(x + sx, y0, z + 0.95), L(x + sx, y0 + 1.35, z + 0.95), L(x + sx, y0 + 1.35, z + 0.48), shutter);
              // a small balcony with an iron railing on every other upper-floor window of the street side
              if (f > 0 && side > 0 && (k + f) % 2 === 0) {
                m.set(K.stone, mm.stone, p.y);
                const bq = L(x + side * 0.4, y0 - 0.2, z); box(m, bq[0], bq[1], bq[2], 0.8, 0.12, 1.5, p.yaw, sill);
                m.set(K.metal, mm.metal);
                const rail = [0.1, 0.1, 0.11, 1];
                const top = L(x + side * 0.78, y0 + 0.75, z); box(m, top[0], top[1], top[2], 0.04, 0.04, 1.5, p.yaw, rail);
                for (let rz = -0.7; rz <= 0.71; rz += 0.14) { const q = L(x + side * 0.78, y0 - 0.08, z + rz); box(m, q[0], q[1], q[2], 0.02, 0.83, 0.02, p.yaw, rail); }
                for (const rz of [-0.74, 0.74]) for (let rx = 0.12; rx < 0.78; rx += 0.16) { const q = L(x + side * rx, y0 - 0.08, z + rz); box(m, q[0], q[1], q[2], 0.02, 0.83, 0.02, p.yaw, rail); }
              }
            }
          }
          break;
        }
        case 'church': {
          m.set(K.plaster, mm.plaster, p.y);
          box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c);
          const hw = p.w / 2 + 0.2, hd = p.d / 2, r = p.w * 0.35;
          const a = L(-hw, p.h, -hd), b = L(hw, p.h, -hd), e = L(hw, p.h, hd), f = L(-hw, p.h, hd), r0 = L(0, p.h + r, -hd), r1 = L(0, p.h + r, hd);
          m.set(K.roof, mm.roof, p.y + p.h); m.quad(a, r0, r1, f, c2); m.quad(r0, b, e, r1, shade(c2, 0.85));
          m.set(K.stone, mm.stone, p.y); m.tri(a, b, r0, c); m.tri(e, f, r1, c);
          // facade: doorway and rose window on the end facing the square
          const z = -hd - 0.03;
          m.set(K.none, mm.wood);
          m.quad(L(-1.2, 0, z), L(1.2, 0, z), L(1.2, 3.8, z), L(-1.2, 3.8, z), [0.3, 0.2, 0.12, 1]);
          m.set(K.glass, mm.glass);
          for (let k = 0; k < 12; k++) {
            const t0 = k / 12 * Math.PI * 2, t1 = (k + 1) / 12 * Math.PI * 2;
            m.tri(L(0, p.h * 0.7, z), L(Math.cos(t0) * 1.4, p.h * 0.7 + Math.sin(t0) * 1.4, z), L(Math.cos(t1) * 1.4, p.h * 0.7 + Math.sin(t1) * 1.4, z), k % 2 ? [0.12, 0.16, 0.35, 1] : [0.4, 0.12, 0.1, 1]);
          }
          break;
        }
        case 'campanile': {
          m.set(K.stone, mm.stone, p.y);
          box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c);
          m.set(K.none, mm.dark);
          for (let s = 0; s < 4; s++) {   // belfry openings
            const a = s * Math.PI / 2, ox = Math.sin(a) * (p.w / 2 + 0.03), oz = Math.cos(a) * (p.d / 2 + 0.03), tx = Math.cos(a), tz = -Math.sin(a);
            const y0 = p.y + p.h - 4.2;
            m.quad([p.x + ox - tx, y0, p.z + oz - tz], [p.x + ox + tx, y0, p.z + oz + tz], [p.x + ox + tx, y0 + 2.6, p.z + oz + tz], [p.x + ox - tx, y0 + 2.6, p.z + oz - tz], dark);
          }
          m.set(K.roof, mm.roof, p.y + p.h);
          cyl(m, p.x, p.y + p.h, p.z, p.w * 0.72, 4.5, 4, c2, null, 0);
          break;
        }
        case 'fountain':
          m.set(K.stone, mm.stone, p.y);
          cyl(m, p.x, p.y, p.z, p.w / 2, p.h, 20, c, [0.3, 0.5, 0.6, 1]);
          cyl(m, p.x, p.y, p.z, 0.35, 2.2, 10, c, c);
          cyl(m, p.x, p.y + 1.6, p.z, 1.1, 0.25, 14, c, [0.3, 0.5, 0.6, 1]);
          break;
        case 'lamp':
          m.set(K.metal, mm.metal);
          cyl(m, p.x, p.y, p.z, 0.08, p.h, 8, c, c);
          box(glow, p.x, p.y + p.h - 0.1, p.z, 0.45, 0.32, 0.45, 0, [1, 0.88, 0.6, 1]);
          break;
        case 'stone_wall': m.set(K.stone, mm.stone, p.y); box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c, shade(c, 1.08)); break;
        case 'parapet': m.set(K.stone, mm.stone, p.y); box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c, shade(c, 1.1)); break;
        case 'tunnel_wall': break;   // inside the tunnel tube, which is drawn with the road
        case 'guard_rail':
          m.set(K.metal, mm.galvanised);
          box(m, p.x, p.y + p.h - 0.35, p.z, 0.08, 0.32, p.d, p.yaw, c);
          for (let k = -p.d / 2; k <= p.d / 2; k += 2) { const q = L(0, 0, k); box(m, q[0], p.y, q[2], 0.1, p.h - 0.2, 0.1, p.yaw, [0.4, 0.4, 0.42, 1]); }
          break;
        case 'barrier': {
          m.set(K.concrete, mm.concrete, p.y);
          const r = p.roll || 0, up = [Math.sin(r) * Math.cos(p.yaw), Math.cos(r), -Math.sin(r) * Math.sin(p.yaw)];
          const at = k => [p.x + up[0] * k, p.y + up[1] * k, p.z + up[2] * k];   // along the (leaning) wall
          box(m, p.x, p.y, p.z, p.w, p.h - 0.25, p.d, p.yaw, c, undefined, r);
          m.set(K.none, mm.paint);
          let q = at(p.h - 0.25); box(m, q[0], q[1], q[2], p.w, 0.25, p.d, p.yaw, c2, undefined, r);
          if (p.v === 1) { m.set(K.metal, mm.galvanised); q = at(p.h); box(m, q[0], q[1], q[2], 0.06, 3.2, p.d, p.yaw, [0.3, 0.32, 0.34, 0.55], undefined, r); }   // catch fence
          break;
        }
        case 'catch_fence': break;   // drawn with the barrier under it; this one only carries the collider
        case 'lighthouse':
          m.set(K.plaster, mm.plaster, p.y);
          for (let k = 0; k < 5; k++) cyl(m, p.x, p.y + k * p.h / 5, p.z, p.w / 2 * (1 - k * 0.05), p.h / 5, 16, k % 2 ? c2 : c, null, p.w / 2 * (1 - (k + 1) * 0.05));
          cyl(glow, p.x, p.y + p.h, p.z, p.w * 0.3, 2.2, 12, [1, 0.95, 0.7, 1], null);
          m.set(K.metal, mm.metal);
          cyl(m, p.x, p.y + p.h + 2.2, p.z, p.w * 0.38, 1.4, 12, [0.15, 0.15, 0.15, 1], null, 0);
          break;
        case 'boat': {
          m.set(K.none, mm.plastic);
          const hl = p.d / 2, hw = p.w / 2;
          const deck = [L(0, 0.9, hl), L(hw, 0.9, hl * 0.4), L(hw, 0.9, -hl), L(-hw, 0.9, -hl), L(-hw, 0.9, hl * 0.4)];
          const keel = [L(0, 0.1, hl * 0.95), L(hw * 0.6, 0, hl * 0.3), L(hw * 0.6, 0, -hl), L(-hw * 0.6, 0, -hl), L(-hw * 0.6, 0, hl * 0.3)];
          for (let k = 0; k < 5; k++) m.quad(keel[k], keel[(k + 1) % 5], deck[(k + 1) % 5], deck[k], c);
          m.set(K.none, mm.wood);
          m.quad(deck[1], deck[2], deck[3], deck[4], c2); m.tri(deck[0], deck[1], deck[4], c2);
          m.set(K.none, mm.plastic);
          box(m, p.x, p.y + 0.9, p.z, p.w * 0.6, 1.0, p.d * 0.3, p.yaw, [0.95, 0.95, 0.93, 1]);
          break;
        }
        case 'bollard': m.set(K.stone, mm.stone, p.y); cyl(m, p.x, p.y, p.z, p.w / 2, p.h, 10, c, c); break;
        case 'cypress': case 'pine': case 'olive': tree(m, p, p.k); break;
        case 'grandstand': {
          // stepped rows of seats rising away from the track, a roof on posts above
          m.set(K.concrete, mm.concrete, p.y);
          const rows = 12, rowD = p.w / rows;
          for (let k = 0; k < rows; k++) {
            const lx = -p.w / 2 + (k + 0.5) * rowD, top = 1.2 + k * (p.h - 4) / rows;
            const q = L(lx, 0, 0);
            box(m, q[0], p.y, q[2], rowD, top, p.d, p.yaw, k % 2 ? c2 : shade(c2, 0.8), k % 3 ? c2 : [0.9, 0.9, 0.9, 1]);
          }
          m.set(K.metal, mm.galvanised);
          const back = L(p.w / 2 + 0.3, 0, 0);
          box(m, back[0], p.y, back[2], 0.6, p.h + 1, p.d, p.yaw, c);
          const roof = L(p.w * 0.1, 0, 0);
          box(m, roof[0], p.y + p.h + 1, roof[2], p.w * 0.85, 0.4, p.d, p.yaw, c);
          for (let k = -p.d / 2 + 4; k < p.d / 2; k += 12) { const q = L(-p.w * 0.3, 0, k); box(m, q[0], p.y, q[2], 0.3, p.h + 1, 0.3, p.yaw, [0.5, 0.52, 0.55, 1]); }
          break;
        }
        case 'garage':
          m.set(K.concrete, mm.concrete, p.y);
          box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c, [0.6, 0.62, 0.65, 1]);
          m.set(K.metal, mm.galvanised);
          for (let k = -p.d / 2 + 5; k < p.d / 2 - 3; k += 8) m.quad(L(p.w / 2 + 0.03, 0.3, k - 2.5), L(p.w / 2 + 0.03, 0.3, k + 2.5), L(p.w / 2 + 0.03, 4, k + 2.5), L(p.w / 2 + 0.03, 4, k - 2.5), shade(c2, 0.9));
          break;
        case 'pylon':
          m.set(K.metal, mm.metal);
          box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c);
          box(glow, p.x, p.y + p.h * 0.45, p.z, p.w + 0.2, p.h * 0.5, p.d + 0.2, p.yaw, [0.95, 0.8, 0.15, 1]);
          break;
        case 'post': m.set(K.metal, mm.galvanised); cyl(m, p.x, p.y, p.z, p.w / 2, p.h, 8, c, c); break;
        case 'flagstand': m.set(K.metal, mm.metal); box(m, p.x, p.y + 6.5, p.z, p.w, p.h, p.d, p.yaw, c, c2); break;
        case 'mast':
          m.set(K.metal, mm.galvanised);
          cyl(m, p.x, p.y, p.z, p.w / 2, p.h, 8, c, c);
          box(glow, p.x, p.y + p.h, p.z, 3.2, 1.6, 0.4, p.yaw, [1, 1, 0.92, 1]);
          break;
        case 'pitbox': {
          m.set(K.paint, mm.paint);
          const y = p.y + 0.06;
          for (const s of [-1, 1]) m.quad(L(-p.w / 2, y - p.y, s * p.d / 2 - 0.15), L(p.w / 2, y - p.y, s * p.d / 2 - 0.15), L(p.w / 2, y - p.y, s * p.d / 2 + 0.15), L(-p.w / 2, y - p.y, s * p.d / 2 + 0.15), c);
          break;
        }
        default: m.set(K.concrete, mm.concrete, p.y); box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c);
      }
    }
    for (const t of tunnelLights) { box(glow, t[0], t[1], t[2], 0.5, 0.12, 1.6, 0, [1, 0.92, 0.7, 1]); light(t[0], t[1] - 0.3, t[2], [1, 0.75, 0.42], 16); }
    stringWires(m);
  }

  // ---------------------------------------------------------------- Japan: buildings, street furniture, the shrine, the car park
  // lights of the map (used after dark): position, colour, how far they reach
  let mapLights = [], signalHeads = [], poles = [];
  const light = (x, y, z, col, range) => mapLights.push({ p: [x, y, z], c: col, r: range });
  const NEON = [[1, 0.15, 0.45], [0.2, 0.85, 1], [1, 0.75, 0.15], [0.55, 1, 0.3], [0.85, 0.3, 1], [1, 0.3, 0.15], [0.95, 0.95, 1]];
  // a seven-segment digit, drawn flat in a plane (o: centre, ux / uy: right and up, one unit = h)
  const SEG = { 0: 'abcdef', 1: 'bc', 2: 'abdeg', 3: 'abcdg', 4: 'bcfg', 5: 'acdfg', 6: 'acdefg', 7: 'abc', 8: 'abcdefg', 9: 'abcdfg' };
  function digit(m, o, ux, uy, nrm, h, ch, col) {
    const w = h * 0.5, t = h * 0.11, P = (a, b) => [o[0] + ux[0] * a + uy[0] * b + nrm[0], o[1] + ux[1] * a + uy[1] * b + nrm[1], o[2] + ux[2] * a + uy[2] * b + nrm[2]];
    const bar = (a0, b0, a1, b1) => m.quad(P(a0, b0), P(a1, b0), P(a1, b1), P(a0, b1), col);
    const segs = { a: [-w / 2, h / 2 - t, w / 2, h / 2], b: [w / 2 - t, 0, w / 2, h / 2], c: [w / 2 - t, -h / 2, w / 2, 0], d: [-w / 2, -h / 2, w / 2, -h / 2 + t], e: [-w / 2, -h / 2, -w / 2 + t, 0], f: [-w / 2, 0, -w / 2 + t, h / 2], g: [-w / 2, -t / 2, w / 2, t / 2] };
    for (const k of SEG[ch] || '') { const q = segs[k]; bar(q[0], q[1], q[2], q[3]); }
  }
  // ---------------------------------------------------------------- Russia in winter
  const SNOW = [0.92, 0.93, 0.96, 1];
  function ruProp(p, m, glow, mm, L, c, c2) {
    const night = curInfo && curInfo.sky === 'night';
    switch (p.k) {
      case 'ru_panel': {
        // a Soviet panel block: rows of windows (the facade shader), the joints between the concrete panels, entrance
        // canopies on the street side, a flat roof under snow; five, nine or sixteen storeys
        const floors = p.v & 63, fh = (p.h - 1) / floors;
        m.set(K.apartment, mm.plaster, p.y);
        box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c, SNOW);
        m.set(K.concrete, mm.concrete, p.y);
        for (let f = 1; f < floors; f++) { const q = L(-p.w / 2 - 0.02, f * fh, 0); box(m, q[0], p.y + f * fh, q[2], 0.06, 0.06, p.d, p.yaw, [0.55, 0.55, 0.53, 1]); }
        for (let k = 1; k < Math.floor(p.d / 6); k++) { const q = L(-p.w / 2 - 0.02, 0, -p.d / 2 + k * 6); box(m, q[0], p.y, q[2], 0.06, p.h, 0.06, p.yaw, [0.55, 0.55, 0.53, 1]); }
        const entrances = Math.max(1, Math.floor(p.d / 16));
        for (let e = 0; e < entrances; e++) {
          const z = -p.d / 2 + (e + 0.5) * p.d / entrances;
          const cn = L(-p.w / 2 - 0.8, 2.5, z); box(m, cn[0], p.y + 2.5, cn[2], 1.6, 0.15, 2.4, p.yaw, [0.5, 0.5, 0.5, 1], SNOW);
          m.set(K.none, [0.45, 0, 0, 1]);
          const dr = L(-p.w / 2 - 0.03, 0.2, z); box(m, dr[0], p.y + 0.2, dr[2], 0.06, 2.1, 1.3, p.yaw, [0.32, 0.22, 0.16, 1]);
          m.set(K.concrete, mm.concrete, p.y);
          if (night) light(cn[0], p.y + 2.3, cn[2], [1, 0.8, 0.5], 6);
        }
        return true;
      }
      case 'ru_shop': {
        // a single-storey shop: big windows, a red signboard (the bright sign in white letters is painted in the shader)
        m.set(K.plaster, mm.plaster, p.y);
        box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c, SNOW);
        m.set(K.glass, mm.glass);
        const g = L(-p.w / 2 - 0.02, 0.6, 0); box(m, g[0], p.y + 0.6, g[2], 0.05, 2.2, p.d * 0.7, p.yaw, [0.08, 0.1, 0.12, 1]);
        if (night) { const q = L(-p.w / 2 - 0.05, 1.7, 0); box(glow, q[0], p.y + 1.7, q[2], 0.02, 1.0, p.d * 0.6, p.yaw, [1, 0.88, 0.62, 1]); }
        m.set(K.paint, mm.paint);
        const sg = L(-p.w / 2 - 0.12, 3.2, 0); box(m, sg[0], p.y + 3.2, sg[2], 0.12, 0.75, p.d * 0.6, p.yaw, [0.72, 0.1, 0.08, 1]);
        for (let k = 0; k < 7; k++) { const q = L(-p.w / 2 - 0.19, 3.42, -p.d * 0.22 + k * p.d * 0.075); box(night ? glow : m, q[0], p.y + 3.42, q[2], 0.02, 0.32, p.d * 0.045, p.yaw, [0.98, 0.98, 0.95, 1]); }
        return true;
      }
      case 'ru_busstop': {
        // a bus shelter: a roof on two posts, a back wall of glass, a bench
        m.set(K.metal, mm.galvanised);
        for (const z of [-p.d / 2 + 0.1, p.d / 2 - 0.1]) { const q = L(0.6, 0, z); cyl(m, q[0], p.y, q[2], 0.05, p.h, 6, [0.4, 0.45, 0.5, 1]); }
        const rf = L(0, p.h, 0); box(m, rf[0], p.y + p.h, rf[2], p.w, 0.12, p.d, p.yaw, c, SNOW);
        m.set(K.glass, mm.glass);
        const bw = L(0.7, 0.3, 0); box(m, bw[0], p.y + 0.3, bw[2], 0.04, p.h - 0.4, p.d - 0.2, p.yaw, [0.4, 0.5, 0.55, 0.5]);
        m.set(K.none, [0.6, 0, 0, 1]);
        const bn = L(0.4, 0.45, 0); box(m, bn[0], p.y + 0.45, bn[2], 0.4, 0.06, p.d * 0.7, p.yaw, [0.3, 0.22, 0.16, 1]);
        return true;
      }
      case 'snowbank': {
        // snow ploughed off the road: a long low mound, rounded with its own soft clumps (matte white, not terrain shading)
        m.set(K.none, [0.85, 0, 0, 1]);
        const f = [Math.sin(p.yaw), 0, Math.cos(p.yaw)];
        for (let k = 0; k < 3; k++) {
          const t = (k - 1) * p.d / 3, cx = p.x + f[0] * t, cz = p.z + f[2] * t;
          leaves(m, cx, p.y + p.h * 0.35, cz, p.w * 0.6, p.h * 0.6, p.d * 0.24, SNOW, (p.x * 3 + p.z * 7 + k) | 0);
        }
        return true;
      }
      case 'ru_lamp': {
        // a tall concrete street lamp with a sodium head on a curved arm
        m.set(K.concrete, mm.concrete, p.y); cyl(m, p.x, p.y, p.z, 0.14, p.h, 8, [0.62, 0.62, 0.6, 1], null, 0.09);
        m.set(K.metal, mm.galvanised);
        const arm = L(0, p.h, 1.4); box(m, (p.x + arm[0]) / 2, p.y + p.h - 0.1, (p.z + arm[2]) / 2, 0.08, 0.08, 1.4, p.yaw, [0.4, 0.4, 0.42, 1]);
        box(glow, arm[0], p.y + p.h - 0.3, arm[2], 0.3, 0.12, 0.55, p.yaw, night ? [1, 0.72, 0.35, 1] : [0.8, 0.78, 0.7, 1]);
        if (night) light(arm[0], p.y + p.h - 0.5, arm[2], [1, 0.7, 0.35], 18);
        return true;
      }
      case 'ru_speed': {
        // a Russian speed limit sign: red ring, white disc, black numbers
        m.set(K.metal, mm.galvanised); cyl(m, p.x, p.y, p.z, 0.04, p.h, 6, [0.6, 0.6, 0.62, 1]);
        m.set(K.paint, mm.paint);
        const f = [Math.sin(p.yaw), 0, Math.cos(p.yaw)], r = [Math.cos(p.yaw), 0, -Math.sin(p.yaw)], o = [p.x + f[0] * 0.05, p.y + p.h - 0.35, p.z + f[2] * 0.05];
        const disc = (rad, col, dz) => { for (let k = 0; k < 16; k++) { const a0 = k / 16 * Math.PI * 2, a1 = (k + 1) / 16 * Math.PI * 2; m.tri([o[0] + f[0] * dz, o[1], o[2] + f[2] * dz], [o[0] + r[0] * Math.cos(a0) * rad + f[0] * dz, o[1] + Math.sin(a0) * rad, o[2] + r[2] * Math.cos(a0) * rad + f[2] * dz], [o[0] + r[0] * Math.cos(a1) * rad + f[0] * dz, o[1] + Math.sin(a1) * rad, o[2] + r[2] * Math.cos(a1) * rad + f[2] * dz], col); } };
        disc(0.35, [0.82, 0.08, 0.08, 1], 0); disc(0.28, [0.96, 0.96, 0.96, 1], 0.01);
        const txt = String(p.v), nr = [f[0] * 0.02, 0, f[2] * 0.02];
        for (let k = 0; k < txt.length; k++) digit(m, [o[0] + r[0] * (k - (txt.length - 1) / 2) * 0.15, o[1], o[2] + r[2] * (k - (txt.length - 1) / 2) * 0.15], r, [0, 1, 0], nr, 0.26, txt[k], [0.05, 0.05, 0.05, 1]);
        return true;
      }
      case 'ru_town': {
        // the town's name at its entrance: a white board with a black border on two posts
        m.set(K.metal, mm.galvanised);
        for (const x of [-p.w / 2 + 0.2, p.w / 2 - 0.2]) { const q = L(x, 0, 0); cyl(m, q[0], p.y, q[2], 0.04, p.h, 6, [0.6, 0.6, 0.62, 1]); }
        m.set(K.paint, mm.paint);
        const b = L(0, p.h - 0.7, 0.05); box(m, b[0], p.y + p.h - 0.7, b[2], p.w, 0.7, 0.04, p.yaw, [0.06, 0.06, 0.06, 1]);
        const w = L(0, p.h - 0.65, 0.08); box(m, w[0], p.y + p.h - 0.65, w[2], p.w - 0.1, 0.6, 0.02, p.yaw, [0.96, 0.96, 0.95, 1]);
        for (let k = 0; k < 9; k++) { const q = L(-p.w * 0.38 + k * p.w * 0.095, p.h - 0.52, 0.1); box(m, q[0], p.y + p.h - 0.52, q[2], p.w * 0.06, 0.3, 0.01, p.yaw, [0.05, 0.05, 0.05, 1]); }
        return true;
      }
      case 'ru_garage': {
        // a lock-up garage: a brick box, a painted steel door, snow on its flat roof
        m.set(K.plaster, mm.plaster, p.y); box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, [0.58, 0.4, 0.32, 1], SNOW);
        m.set(K.metal, mm.metal); const dr = L(0, 0.05, -p.d / 2 - 0.02); box(m, dr[0], p.y + 0.05, dr[2], p.w - 0.5, 2.1, 0.05, p.yaw, c);
        return true;
      }
      case 'ru_izba': {
        // a log house: walls of round logs (dark bands), carved and painted window frames, a pitched roof under snow,
        // a chimney, a door on the yard side
        m.set(K.none, [0.65, 0, 0, 1], p.y);
        const wallH = 3.4, base = p.h - 6.4;
        box(m, p.x, p.y, p.z, p.w, base + wallH, p.d, p.yaw, c);
        for (let k = 0; k < 12; k++) { const y = base + k * wallH / 12; for (const sx of [-1, 1]) { const q = L(sx * (p.w / 2 + 0.03), y, 0); box(m, q[0], p.y + y, q[2], 0.06, 0.07, p.d + 0.1, p.yaw, shadeArr(c, 0.75)); } }
        // windows with carved frames (nalichniki) in the trim colour, three on the street side
        for (let k = 0; k < 3; k++) {
          const z = -p.d / 2 + (k + 0.5) * p.d / 3, q = L(-p.w / 2 - 0.06, base + 1.1, z);
          m.set(K.glass, mm.glass); box(m, q[0], p.y + base + 1.1, q[2], 0.04, 1.2, 0.8, p.yaw, [0.1, 0.12, 0.14, 1]);
          if (night && (k + (p.v | 0)) % 2 === 0) box(glow, q[0], p.y + base + 1.15, q[2], 0.02, 1.1, 0.7, p.yaw, [1, 0.78, 0.45, 1]);
          m.set(K.paint, mm.paint);
          const tf = L(-p.w / 2 - 0.09, base + 2.3, z); box(m, tf[0], p.y + base + 2.3, tf[2], 0.05, 0.3, 1.1, p.yaw, c2);
          const bf = L(-p.w / 2 - 0.09, base + 0.95, z); box(m, bf[0], p.y + base + 0.95, bf[2], 0.05, 0.14, 1.0, p.yaw, c2);
          for (const dz of [-0.47, 0.47]) { const sf = L(-p.w / 2 - 0.09, base + 1.1, z + dz); box(m, sf[0], p.y + base + 1.1, sf[2], 0.05, 1.2, 0.1, p.yaw, c2); }
        }
        // the roof: two snow-covered slopes and a gable
        const ridge = base + wallH + 2.6, rf = (sx) => { const q = L(sx * p.w * 0.26, base + wallH + 1.3, 0); box(m, q[0], p.y + base + wallH + 1.05, q[2], p.w * 0.6, 0.18, p.d + 0.8, p.yaw, SNOW, SNOW, sx * 0.72); };
        m.set(K.roof, mm.roof); rf(-1); rf(1);
        m.set(K.none, [0.65, 0, 0, 1]);
        const gb = L(0, base + wallH, p.d / 2 + 0.02); box(m, gb[0], p.y + base + wallH, gb[2], p.w * 0.7, ridge - base - wallH - 0.3, 0.06, p.yaw, shadeArr(c, 0.9));
        m.set(K.stone, mm.stone); const ch = L(p.w * 0.2, base + wallH + 1.5, -p.d * 0.2); box(m, ch[0], p.y + base + wallH + 1.5, ch[2], 0.6, 2.0, 0.6, p.yaw, [0.55, 0.3, 0.25, 1], SNOW);
        return true;
      }
      case 'ru_fence': {
        // a picket fence along the street: two rails and close pickets
        m.set(K.none, [0.7, 0, 0, 1]);
        const f = [Math.sin(p.yaw), 0, Math.cos(p.yaw)];
        for (const y of [0.35, 0.95]) box(m, p.x, p.y + y, p.z, 0.05, 0.07, p.d, p.yaw, shadeArr(c, 0.85));
        for (let k = 0; k * 0.22 < p.d; k++) { const t = -p.d / 2 + k * 0.22; box(m, p.x + f[0] * t, p.y, p.z + f[2] * t, 0.03, p.h, 0.09, p.yaw, c, SNOW); }
        return true;
      }
      case 'ru_church': {
        // a small village church: whitewashed walls, a drum and an onion dome in blue with a gold cross, a bell tower
        m.set(K.plaster, mm.plaster, p.y);
        const body = p.h - 21;
        box(m, p.x, p.y, p.z, p.w, body + 8, p.d, p.yaw, c, SNOW);
        const tw = L(0, 0, -p.d / 2 + 2.5); box(m, tw[0], p.y, tw[2], 4, body + 14, 4, p.yaw, c, SNOW);
        const dr = L(0, 0, 2); cyl(m, dr[0], p.y + body + 8, dr[2], 2.4, 4, 16, c);
        m.set(K.paint, mm.paint);
        for (let k = 0; k < 6; k++) { const f = k / 5, r = 2.6 * Math.sin(Math.PI * (0.15 + 0.7 * f)) + 0.3 * (1 - f); cyl(m, dr[0], p.y + body + 12 + k * 0.85, dr[2], Math.max(0.2, r), 0.85, 16, c2, null, Math.max(0.15, 2.6 * Math.sin(Math.PI * (0.15 + 0.7 * (k + 1) / 5)) + 0.3 * (1 - (k + 1) / 5))); }
        m.set(K.metal, mm.metal);
        cyl(m, dr[0], p.y + body + 17.1, dr[2], 0.06, 2.2, 6, [0.85, 0.7, 0.25, 1]);
        box(m, dr[0], p.y + body + 18.4, dr[2], 0.9, 0.08, 0.08, p.yaw + Math.PI / 2, [0.85, 0.7, 0.25, 1]);
        return true;
      }
      case 'birch': case 'spruce': tree(m, p, p.k); return true;
    }
    return false;
  }
  const shadeArr = (c, k) => [c[0] * k, c[1] * k, c[2] * k, c[3] === undefined ? 1 : c[3]];

  function jpProp(p, m, glow, mm, L, c, c2) {
    const night = curInfo && curInfo.sky === 'night';
    const fw = (lx, ly, lz) => L(lx, ly, lz);
    switch (p.k) {
      case 'jp_office': {
        // a tower: curtain-wall glass in a grid of mullions (the shader paints the grid and lights the offices at night),
        // a glass lobby at street level, a parapet and plant on the roof, a red aviation light on the tall ones
        const floors = p.v & 63;
        m.set(K.office, [0.12, 0.3, 0.8, 1], p.y);
        box(m, p.x, p.y + 4.2, p.z, p.w, p.h - 4.2, p.d, p.yaw, c, [0.4, 0.4, 0.42, 1]);
        m.set(K.glass, mm.glass); box(m, p.x, p.y, p.z, p.w - 0.6, 4.2, p.d - 0.6, p.yaw, [0.06, 0.07, 0.08, 1]);
        m.set(K.concrete, mm.concrete, p.y);
        box(m, p.x, p.y + 4.0, p.z, p.w + 0.4, 0.4, p.d + 0.4, p.yaw, [0.5, 0.5, 0.52, 1]);
        box(m, p.x, p.y + p.h, p.z, p.w, 0.9, p.d, p.yaw, [0.55, 0.55, 0.57, 1]);
        const r1 = L(p.w * 0.15, p.h + 0.9, -p.d * 0.2); box(m, r1[0], r1[1], r1[2], p.w * 0.35, 2.4, p.d * 0.3, p.yaw, [0.45, 0.46, 0.48, 1]);
        m.set(K.metal, mm.galvanised);
        for (let k = 0; k < 4; k++) { const q = L(-p.w * 0.3 + k * 1.6, p.h + 0.9, p.d * 0.25); box(m, q[0], q[1], q[2], 1.2, 1.1, 1.0, p.yaw, [0.7, 0.7, 0.72, 1]); }
        if (floors > 10) {
          // the aviation warning light stands on a short mast on top of the plant room (r1: 2.4 m tall on the roof)
          const mx = p.w * 0.15, mz = -p.d * 0.2, top = p.h + 0.9 + 2.4;
          const ms = L(mx, top, mz); box(m, ms[0], ms[1], ms[2], 0.08, 1.2, 0.08, p.yaw, [0.7, 0.7, 0.72, 1]);
          const q = L(mx, top + 1.2, mz); box(glow, q[0], q[1], q[2], 0.26, 0.22, 0.26, p.yaw, [1, 0.1, 0.05, 1]);
        }
        const e = L(-p.w / 2 - 0.2, 0, 0); light(e[0], p.y + 3, e[2], [1, 0.95, 0.85], 14);
        return true;
      }
      case 'jp_mansion': {
        // an apartment block: tiled walls with rows of windows (the shader), a balcony on every floor of the street side with a
        // frosted panel front and an air conditioner unit, an entrance canopy
        const floors = p.v & 63, fh = (p.h - 1) / floors;
        m.set(K.apartment, mm.plaster, p.y);
        box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c, [0.5, 0.5, 0.5, 1]);
        for (let f = 1; f < floors; f++) {
          const y = f * fh + 0.3;
          m.set(K.concrete, mm.concrete, p.y);
          const sl = L(-p.w / 2 - 0.65, y, 0); box(m, sl[0], p.y + y, sl[2], 1.3, 0.18, p.d - 0.4, p.yaw, [0.75, 0.75, 0.73, 1]);
          m.set(K.none, [0.25, 0, 0.3, 0.9]);
          const fr = L(-p.w / 2 - 1.26, y + 0.18, 0); box(m, fr[0], p.y + y + 0.18, fr[2], 0.08, 1.0, p.d - 0.4, p.yaw, [0.78, 0.8, 0.82, 1]);
          m.set(K.metal, mm.galvanised);
          const ac = L(-p.w / 2 - 0.45, y + 0.18, p.d * 0.3 - 0.5); box(m, ac[0], p.y + y + 0.18, ac[2], 0.35, 0.6, 0.8, p.yaw, [0.85, 0.85, 0.83, 1]);
        }
        m.set(K.metal, mm.metal);
        const cn = L(-p.w / 2 - 1.2, 2.6, p.d * 0.3); box(m, cn[0], p.y + 2.6, cn[2], 2.4, 0.15, 2.6, p.yaw, [0.35, 0.36, 0.38, 1]);
        light(cn[0], p.y + 2.5, cn[2], [1, 0.9, 0.7], 7);
        return true;
      }
      case 'jp_shop': {
        // a shophouse: glass shopfront (lit inside at night), a coloured awning, a signboard over it, apartments above
        const floors = p.v & 63;
        m.set(K.apartment, mm.plaster, p.y);
        box(m, p.x, p.y + 3.4, p.z, p.w, p.h - 3.4, p.d, p.yaw, c, [0.45, 0.45, 0.46, 1]);
        m.set(K.none, mm.dark); box(m, p.x, p.y, p.z, p.w - 0.4, 3.4, p.d - 0.2, p.yaw, [0.2, 0.2, 0.21, 1]);
        const sf = L(-p.w / 2 + 0.15, 0, 0), fr = [Math.cos(p.yaw), -Math.sin(p.yaw)];
        m.set(K.glass, mm.glass);
        const g0 = L(-p.w / 2 + 0.1, 0.1, -p.d / 2 + 0.5), g1 = L(-p.w / 2 + 0.1, 0.1, p.d / 2 - 0.5), g2 = L(-p.w / 2 + 0.1, 2.7, p.d / 2 - 0.5), g3 = L(-p.w / 2 + 0.1, 2.7, -p.d / 2 + 0.5);
        m.quad(g0, g1, g2, g3, [0.05, 0.06, 0.07, 1]);
        const inside = [0.95 * c2[0] * 0.4 + 0.55, 0.9 * c2[1] * 0.3 + 0.55, 0.8 * c2[2] * 0.3 + 0.45, 1];
        if (night) { const q = [L(-p.w / 2 + 0.6, 0.1, -p.d / 2 + 0.5), L(-p.w / 2 + 0.6, 0.1, p.d / 2 - 0.5), L(-p.w / 2 + 0.6, 2.7, p.d / 2 - 0.5), L(-p.w / 2 + 0.6, 2.7, -p.d / 2 + 0.5)]; glow.quad(q[0], q[1], q[2], q[3], inside); }
        m.set(K.none, mm.plastic);
        const aw = L(-p.w / 2 - 0.7, 2.75, 0); box(m, aw[0], p.y + 2.75, aw[2], 1.4, 0.12, p.d - 0.3, p.yaw, [c2[0] * 0.7 + 0.15, c2[1] * 0.5 + 0.1, c2[2] * 0.5 + 0.1, 1], undefined, 0.25);
        const sb = L(-p.w / 2 - 0.12, 2.95, 0); box(glow, sb[0], p.y + 2.95, sb[2], 0.15, 0.55, p.d - 0.6, p.yaw, [0.95, 0.93, 0.85, 1]);
        light(sf[0] - fr[0] * 2, p.y + 2.4, sf[1] - fr[1] * 2, inside.slice(0, 3), 9);
        if (floors > 1) { m.set(K.metal, mm.metal); const r = L(p.w * 0.2, p.h, 0); box(m, r[0], r[1], r[2], 1.6, 1.8, 1.6, p.yaw, [0.5, 0.5, 0.52, 1]); }
        return true;
      }
      case 'konbini': {
        // a convenience store: all-glass front, a striped fascia band in its own colours, bright inside day and night
        m.set(K.concrete, mm.concrete, p.y);
        box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, [0.85, 0.85, 0.83, 1], [0.55, 0.55, 0.56, 1]);
        m.set(K.glass, mm.glass);
        m.quad(L(-p.w / 2 - 0.02, 0.1, -p.d / 2 + 0.6), L(-p.w / 2 - 0.02, 0.1, p.d / 2 - 0.6), L(-p.w / 2 - 0.02, 3.0, p.d / 2 - 0.6), L(-p.w / 2 - 0.02, 3.0, -p.d / 2 + 0.6), [0.05, 0.06, 0.07, 1]);
        const q = [L(-p.w / 2 + 0.5, 0.1, -p.d / 2 + 0.6), L(-p.w / 2 + 0.5, 0.1, p.d / 2 - 0.6), L(-p.w / 2 + 0.5, 3.0, p.d / 2 - 0.6), L(-p.w / 2 + 0.5, 3.0, -p.d / 2 + 0.6)];
        glow.quad(q[0], q[1], q[2], q[3], [0.95, 0.97, 1, 1]);
        const bands = [[c2[0] * 0.3 + 0.05, c2[1] * 0.6 + 0.3, c2[2] * 0.3 + 0.1, 1], [0.97, 0.97, 0.97, 1], [c2[2] * 0.7 + 0.2, c2[0] * 0.3 + 0.1, 0.12, 1]];
        for (let k = 0; k < 3; k++) { const b = L(-p.w / 2 - 0.08, 3.2 + k * 0.4, 0); box(glow, b[0], p.y + 3.2 + k * 0.4, b[2], 0.12, 0.4, p.d, p.yaw, bands[k]); }
        const e = L(-p.w / 2 - 3, 0, 0); light(e[0], p.y + 3, e[2], [0.95, 0.97, 1], 18);
        return true;
      }
      case 'jp_house': {
        // a two-storey house: rendered or sided walls, aluminium windows, a dark tiled hip roof with deep eaves, a block wall in front
        m.set(K.plaster, mm.plaster, p.y);
        box(m, p.x, p.y, p.z, p.w, p.h - 0.2, p.d, p.yaw, c);
        const top = p.y + p.h - 0.2, hw = p.w / 2 + 0.7, hd = p.d / 2 + 0.7, rise = Math.min(p.w, p.d) * 0.32;
        m.set(K.roof, mm.roof, top);
        const a = L(-hw, p.h - 0.2, -hd), b = L(hw, p.h - 0.2, -hd), e = L(hw, p.h - 0.2, hd), f = L(-hw, p.h - 0.2, hd), r0 = L(0, p.h - 0.2 + rise, -hd * 0.35), r1 = L(0, p.h - 0.2 + rise, hd * 0.35);
        m.quad(a, r0, r1, f, c2); m.quad(r0, b, e, r1, shade(c2, 0.85)); m.tri(a, b, r0, shade(c2, 0.92)); m.tri(e, f, r1, shade(c2, 0.8));
        // a middle eave between the floors, windows with grey frames on the street side
        const mid = L(0, 3.0, 0); box(m, mid[0], p.y + 3.0, mid[2], p.w + 0.9, 0.12, p.d + 0.9, p.yaw, shade(c2, 0.9));
        for (let fl = 0; fl < 2; fl++) for (const z of [-p.d * 0.25, p.d * 0.25]) {
          const y0 = 0.9 + fl * 3.0;
          m.set(K.glass, mm.glass);
          m.quad(L(-p.w / 2 - 0.03, y0, z - 0.7), L(-p.w / 2 - 0.03, y0, z + 0.7), L(-p.w / 2 - 0.03, y0 + 1.2, z + 0.7), L(-p.w / 2 - 0.03, y0 + 1.2, z - 0.7), [0.05, 0.06, 0.07, 1]);
          m.set(K.metal, mm.metal);
          const fq = L(-p.w / 2 - 0.05, y0 - 0.05, z); box(m, fq[0], p.y + y0 - 0.05, fq[2], 0.06, 0.06, 1.5, p.yaw, [0.62, 0.63, 0.64, 1]);
          if (night && hash01(p.x * 3 + z + fl) < 0.55) { const q = [L(-p.w / 2 + 0.05, y0, z - 0.68), L(-p.w / 2 + 0.05, y0, z + 0.68), L(-p.w / 2 + 0.05, y0 + 1.18, z + 0.68), L(-p.w / 2 + 0.05, y0 + 1.18, z - 0.68)]; glow.quad(q[0], q[1], q[2], q[3], [0.98, 0.82, 0.55, 1]); }
        }
        m.set(K.concrete, mm.concrete, p.y);
        const wall = L(-p.w / 2 - 1.1, 0, 0); box(m, wall[0], p.y + 0.2, wall[2], 0.15, 1.1, p.d, p.yaw, [0.62, 0.61, 0.58, 1]);
        if (hash01(p.z * 7 + p.x) < 0.4) light(wall[0], p.y + 2.2, wall[2], [1, 0.85, 0.6], 6);
        return true;
      }
      case 'neon': {
        // a sign: a dark frame and glowing characters (blocks with gaps, as letters look from a distance), its glow on the street
        const col = NEON[p.v & 7] || NEON[0], vertical = (p.v & 16) !== 0;
        m.set(K.metal, mm.metal);
        box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, [0.08, 0.08, 0.09, 1]);
        const cells = vertical ? Math.max(2, Math.round(p.h / 0.75)) : Math.max(2, Math.round(p.d / 0.75));
        for (let k = 0; k < cells; k++) {
          const t0 = (k + 0.12) / cells, t1 = (k + 0.88) / cells;
          const s = hash01(p.x + p.z * 3 + k);
          const q = vertical ? [L(-p.w / 2 - 0.02, p.h * t0, -p.d * 0.36), L(-p.w / 2 - 0.02, p.h * t0, p.d * 0.36), L(-p.w / 2 - 0.02, p.h * t1, p.d * 0.36), L(-p.w / 2 - 0.02, p.h * t1, -p.d * 0.36)]
            : [L(-p.w / 2 - 0.02, p.h * 0.15, -p.d / 2 + p.d * t0), L(-p.w / 2 - 0.02, p.h * 0.15, -p.d / 2 + p.d * t1), L(-p.w / 2 - 0.02, p.h * 0.85, -p.d / 2 + p.d * t1), L(-p.w / 2 - 0.02, p.h * 0.85, -p.d / 2 + p.d * t0)];
          const k2 = 0.75 + 0.25 * s;
          glow.quad(q[0], q[1], q[2], q[3], [col[0] * k2, col[1] * k2, col[2] * k2, 1]);
        }
        const e = L(-p.w / 2 - 1.5, p.h * 0.5, 0); light(e[0], e[1], e[2], col.map(v => v * 0.6), 10);
        return true;
      }
      case 'vending': {
        m.set(K.none, mm.plastic); box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, [c[0], c[1], c[2], 1]);
        const f = [L(-p.w / 2 - 0.01, 0.95, -p.d / 2 + 0.06), L(-p.w / 2 - 0.01, 0.95, p.d / 2 - 0.06), L(-p.w / 2 - 0.01, 1.75, p.d / 2 - 0.06), L(-p.w / 2 - 0.01, 1.75, -p.d / 2 + 0.06)];
        glow.quad(f[0], f[1], f[2], f[3], [0.9, 0.95, 1, 1]);
        const e = L(-p.w / 2 - 1, 1.2, 0); light(e[0], e[1], e[2], [0.8, 0.9, 1], 5);
        return true;
      }
      case 'utility_pole': {
        // a concrete pole with two cross arms and insulators, a transformer on some; the wires are strung later
        m.set(K.concrete, mm.concrete, p.y);
        cyl(m, p.x, p.y, p.z, p.w / 2, p.h, 8, c, c, p.w * 0.32);
        m.set(K.metal, mm.galvanised);
        for (const y of [p.h - 0.4, p.h - 1.3]) { const q = L(0, y, 0); box(m, q[0], q[1], q[2], 1.9, 0.1, 0.1, p.yaw, [0.4, 0.4, 0.42, 1]); }
        if (hash01(p.x + p.z) < 0.35) cyl(m, ...L(0.32, p.h - 3.4, 0), 0.25, 0.9, 8, [0.6, 0.62, 0.64, 1], [0.5, 0.5, 0.52, 1]);
        poles.push({ p: [p.x, p.y + p.h - 0.4, p.z], yaw: p.yaw, line: p.v });
        return true;
      }
      case 'jp_lamp': {
        // a street light: a grey pole, a curved arm reaching over the road, an LED head
        m.set(K.metal, mm.galvanised);
        cyl(m, p.x, p.y, p.z, 0.11, p.h, 8, c, c, 0.08);
        const fwd = [Math.sin(p.yaw), Math.cos(p.yaw)], reach = 1.8;
        box(m, p.x + fwd[0] * reach * 0.5, p.y + p.h, p.z + fwd[1] * reach * 0.5, 0.08, 0.08, reach, p.yaw, c);
        const hx = p.x + fwd[0] * reach, hz = p.z + fwd[1] * reach;
        box(m, hx, p.y + p.h - 0.15, hz, 0.35, 0.15, 0.7, p.yaw, [0.3, 0.3, 0.32, 1]);
        box(glow, hx, p.y + p.h - 0.17, hz, 0.3, 0.02, 0.6, p.yaw, p.v === 1 ? [1, 0.82, 0.55, 1] : [0.95, 0.97, 1, 1]);
        light(hx, p.y + p.h - 0.4, hz, p.v === 1 ? [1, 0.78, 0.5] : [0.92, 0.95, 1], 22);
        return true;
      }
      case 'traffic_light': {
        // a signal: a pole with an arm out over the lanes and a horizontal three-lamp head (the lamps are lit each frame)
        m.set(K.metal, mm.galvanised);
        cyl(m, p.x, p.y, p.z, 0.1, p.h, 8, [0.55, 0.56, 0.58, 1], [0.55, 0.56, 0.58, 1]);
        const toRoad = [Math.cos(p.yaw), -Math.sin(p.yaw)], reach = Math.max(1.5, (p.c2 && p.c2[0]) || 3) * 0.8;
        // (the head stands out over the lane: towards the road's centre, which is to the pole's right as the driver sees it)
        const arm = [-toRoad[0], -toRoad[1]];
        box(m, p.x + arm[0] * reach * 0.5, p.y + p.h - 0.2, p.z + arm[1] * reach * 0.5, reach, 0.1, 0.1, p.yaw, [0.5, 0.51, 0.53, 1]);
        const hx = p.x + arm[0] * reach, hz = p.z + arm[1] * reach, hy = p.y + p.h - 0.55;
        m.set(K.none, mm.plastic);
        box(m, hx, hy - 0.2, hz, 1.25, 0.42, 0.25, p.yaw, [0.16, 0.17, 0.18, 1]);
        signalHeads.push({ x: hx, y: hy, z: hz, yaw: p.yaw, group: p.v & 1, junction: p.v >> 1 });
        // a pedestrian signal on the pole
        box(m, p.x, p.y + 2.4, p.z, 0.3, 0.6, 0.3, p.yaw, [0.16, 0.17, 0.18, 1]);
        return true;
      }
      case 'sign_stop': {
        m.set(K.metal, mm.galvanised); cyl(m, p.x, p.y, p.z, 0.04, p.h, 6, [0.6, 0.6, 0.62, 1]);
        // the Japanese stop sign: a red inverted triangle with a white border
        m.set(K.paint, mm.paint);
        const f = [Math.sin(p.yaw), Math.cos(p.yaw)], r = [Math.cos(p.yaw), -Math.sin(p.yaw)], o = [p.x + f[0] * 0.05, p.y + p.h - 0.35, p.z + f[1] * 0.05];
        const tri = (s, col, dz) => { const top = 0.36 * s, bot = -0.44 * s; m.tri([o[0] - r[0] * 0.5 * s + f[0] * dz, o[1] + top, o[2] - r[1] * 0.5 * s + f[1] * dz], [o[0] + r[0] * 0.5 * s + f[0] * dz, o[1] + top, o[2] + r[1] * 0.5 * s + f[1] * dz], [o[0] + f[0] * dz, o[1] + bot, o[2] + f[1] * dz], col); };
        tri(1, [0.95, 0.95, 0.95, 1], 0); tri(0.82, [0.82, 0.08, 0.08, 1], 0.01);
        return true;
      }
      case 'sign_speed': {
        m.set(K.metal, mm.galvanised); cyl(m, p.x, p.y, p.z, 0.04, p.h, 6, [0.6, 0.6, 0.62, 1]);
        // a round speed limit sign: red ring, white disc, blue numbers
        m.set(K.paint, mm.paint);
        const f = [Math.sin(p.yaw), 0, Math.cos(p.yaw)], r = [Math.cos(p.yaw), 0, -Math.sin(p.yaw)], o = [p.x + f[0] * 0.05, p.y + p.h - 0.35, p.z + f[2] * 0.05];
        const disc = (rad, col, dz) => { for (let k = 0; k < 16; k++) { const a0 = k / 16 * Math.PI * 2, a1 = (k + 1) / 16 * Math.PI * 2; m.tri([o[0] + f[0] * dz, o[1], o[2] + f[2] * dz], [o[0] + r[0] * Math.cos(a0) * rad + f[0] * dz, o[1] + Math.sin(a0) * rad, o[2] + r[2] * Math.cos(a0) * rad + f[2] * dz], [o[0] + r[0] * Math.cos(a1) * rad + f[0] * dz, o[1] + Math.sin(a1) * rad, o[2] + r[2] * Math.cos(a1) * rad + f[2] * dz], col); } };
        disc(0.4, [0.82, 0.08, 0.08, 1], 0); disc(0.31, [0.95, 0.95, 0.95, 1], 0.01);
        const txt = String(p.v), nr = [f[0] * 0.02, 0, f[2] * 0.02];
        for (let k = 0; k < txt.length; k++) digit(m, [o[0] + r[0] * (k - (txt.length - 1) / 2) * 0.17, o[1], o[2] + r[2] * (k - (txt.length - 1) / 2) * 0.17], r, [0, 1, 0], nr, 0.3, txt[k], [0.1, 0.25, 0.65, 1]);
        return true;
      }
      case 'sign_gantry': {
        // over the expressway: a beam and a big green direction board, white lettering and an arrow (plain shapes)
        m.set(K.metal, mm.galvanised);
        box(m, p.x, p.y + p.h, p.z, p.w, 0.3, 0.3, p.yaw + Math.PI / 2, [0.6, 0.62, 0.65, 1]);
        m.set(K.paint, mm.paint);
        const f = [Math.sin(p.yaw), Math.cos(p.yaw)];
        const bx = p.x - f[0] * 0.2, bz = p.z - f[1] * 0.2;
        box(m, bx, p.y + p.h - 2.3, bz, p.w * 0.55, 2.2, 0.12, p.yaw + Math.PI / 2, [0.05, 0.4, 0.2, 1]);
        const r = [Math.cos(p.yaw), -Math.sin(p.yaw)];
        for (let k = 0; k < 3; k++) for (let j = 0; j < 4; j++) {
          const w = 0.5 + hash01(k * 7 + j + p.v * 13) * 0.6, cx = -p.w * 0.2 + j * 1.3, cy = p.y + p.h - 0.6 - k * 0.55;
          box(m, bx - f[0] * 0.07 + r[0] * cx, cy, bz - f[1] * 0.07 + r[1] * cx, w, 0.28, 0.02, p.yaw + Math.PI / 2, [0.95, 0.95, 0.95, 1]);
        }
        if (night) light(bx - f[0] * 2, p.y + p.h - 1, bz - f[1] * 2, [0.8, 0.85, 0.9], 10);
        return true;
      }
      case 'sound_wall':
        m.set(K.concrete, mm.concrete, p.y); box(m, p.x, p.y, p.z, p.w, 1.0, p.d, p.yaw, [0.62, 0.62, 0.6, 1]);
        m.set(K.metal, mm.galvanised); box(m, p.x, p.y + 1.0, p.z, p.w * 0.6, p.h - 1.0, p.d, p.yaw, c);
        return true;
      case 'median':
        m.set(K.concrete, mm.concrete, p.y); box(m, p.x, p.y, p.z, p.w, p.h * 0.35, p.d, p.yaw, c); box(m, p.x, p.y + p.h * 0.35, p.z, p.w * 0.45, p.h * 0.65, p.d, p.yaw, c);
        return true;
      case 'torii': {
        // the gate's two beams: the curved black-capped kasagi on top, the nuki through the pillars below it
        m.set(K.paint, [0.5, 0, 0.3, 1]);
        const t = L(0, p.h, 0); box(m, t[0], t[1], t[2], 0.5, 0.35, p.w + 1.6, p.yaw, c);
        box(m, t[0], t[1] + 0.35, t[2], 0.6, 0.18, p.w + 2.0, p.yaw, [0.08, 0.08, 0.08, 1]);
        const n2 = L(0, p.h - 1.1, 0); box(m, n2[0], n2[1], n2[2], 0.3, 0.3, p.w + 0.6, p.yaw, c);
        return true;
      }
      case 'stone_lantern': {
        m.set(K.stone, mm.stone, p.y);
        cyl(m, p.x, p.y, p.z, 0.35, 0.25, 6, c, c); cyl(m, p.x, p.y + 0.25, p.z, 0.12, 0.7, 6, c, c);
        box(m, p.x, p.y + 0.95, p.z, 0.5, 0.35, 0.5, p.yaw, c); cyl(m, p.x, p.y + 1.3, p.z, 0.45, 0.35, 6, c, null, 0.05);
        if (night) { box(glow, p.x, p.y + 1.02, p.z, 0.3, 0.2, 0.52, p.yaw, [1, 0.75, 0.4, 1]); light(p.x, p.y + 1.1, p.z, [1, 0.7, 0.35], 5); }
        return true;
      }
      case 'shrine': {
        // a small hall: dark wood, a sweeping tiled roof with deep eaves, a raised floor
        m.set(K.none, mm.wood);
        box(m, p.x, p.y, p.z, p.w, 0.9, p.d, p.yaw, [0.3, 0.22, 0.15, 1]);
        box(m, p.x, p.y + 0.9, p.z, p.w - 1.2, p.h - 3.4, p.d - 1.2, p.yaw, c);
        m.set(K.roof, mm.roof, p.y + p.h - 2.5);
        const top = p.h - 2.5, hw = p.w / 2 + 1.4, hd = p.d / 2 + 1.4;
        const a = L(-hw, top, -hd), b = L(hw, top, -hd), e = L(hw, top, hd), f = L(-hw, top, hd), r0 = L(0, top + 2.6, -hd * 0.8), r1 = L(0, top + 2.6, hd * 0.8);
        m.quad(a, r0, r1, f, c2); m.quad(r0, b, e, r1, shade(c2, 0.85)); m.tri(a, b, r0, c2); m.tri(e, f, r1, c2);
        return true;
      }
      case 'paddy': {
        // a rice paddy: water among rows of young rice, earth banks round it
        m.set(K.paddy, [0.1, 0, 0.6, 1], p.y);
        box(m, p.x, p.y - 0.1, p.z, p.w, 0.12, p.d, p.yaw, [0.25, 0.3, 0.22, 1]);
        m.set(K.none, mm.ground);
        for (const s of [-1, 1]) { box(m, p.x + s * p.w / 2, p.y - 0.1, p.z, 0.6, 0.3, p.d + 0.6, p.yaw, [0.42, 0.38, 0.28, 1]); box(m, p.x, p.y - 0.1, p.z + s * p.d / 2, p.w + 0.6, 0.3, 0.6, p.yaw, [0.42, 0.38, 0.28, 1]); }
        return true;
      }
      case 'cedar': case 'maple': tree(m, p, p.k); return true;
      case 'deck': case 'ramp': {
        // a car park floor or ramp: concrete with painted bays on top, lit underneath at night
        m.set(p.k === 'deck' ? K.parking : K.concrete, mm.concrete, p.y);
        box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c, undefined, 0, p.pitch || 0);
        if (p.k === 'deck') for (let x = -p.w / 2 + 3; x < p.w / 2 - 1; x += 7) for (let z = -p.d / 2 + 3; z < p.d / 2 - 1; z += 8) {
          const q = L(x, 0, z);
          box(glow, q[0], p.y - 0.03, q[2], 1.2, 0.03, 0.15, p.yaw, [0.95, 0.97, 1, 1]);
          if (night && (x + z) % 2 === 0) light(q[0], p.y - 0.4, q[2], [0.9, 0.95, 1], 9);
        }
        return true;
      }
      case 'lot_gate': {
        // the drift lot's gate: a board across the tops of its two posts (the posts are props of their own), a white P on
        // blue on both faces, lit at night - the way in and out is plain to see from the lot and from the road
        m.set(K.metal, mm.galvanised);
        box(m, p.x, p.y + p.h - 0.08, p.z, 0.14, 0.1, p.w, 0, [0.6, 0.61, 0.63, 1]);
        m.set(K.none, [0.45, 0, 0, 1]);
        box(m, p.x, p.y + p.h - 0.9, p.z, 0.1, 0.8, 2.2, 0, [0.05, 0.22, 0.6, 1]);
        for (const fx of [-0.06, 0.06]) {
          const x = p.x + fx, w = [0.95, 0.95, 0.95, 1], y0 = p.y + p.h - 0.82, sx = Math.abs(fx) * 0.5;
          box(m, x, y0, p.z - 0.18, sx, 0.64, 0.1, 0, w);           // the upright of the P
          box(m, x, y0 + 0.54, p.z - 0.02, sx, 0.1, 0.36, 0, w);     // its top
          box(m, x, y0 + 0.28, p.z - 0.02, sx, 0.1, 0.36, 0, w);     // the bowl's lower edge
          box(m, x, y0 + 0.28, p.z + 0.16, sx, 0.36, 0.1, 0, w);     // the bowl's outer side
        }
        if (night) light(p.x - 1.5, p.y + p.h - 0.5, p.z, [0.85, 0.9, 1], 12);
        return true;
      }
      case 'pillar': m.set(K.concrete, mm.concrete, p.y); cyl(m, p.x, p.y, p.z, p.w / 2, p.h, 10, c, c); return true;
      case 'garage_wall': case 'kerb_block': m.set(K.concrete, mm.concrete, p.y); box(m, p.x, p.y, p.z, p.w, p.h, p.d, p.yaw, c); return true;
    }
    return false;
  }
  const hash01 = v => { const x = Math.sin(v * 12.9898 + 4.1414) * 43758.5453; return x - Math.floor(x); };
  // the wires between successive poles of a line: three cables each, hanging in a curve
  function stringWires(m) {
    m.set(K.none, [0.6, 0, 0, 1]);
    for (let i = 0; i + 1 < poles.length; i++) {
      const a = poles[i], b = poles[i + 1];
      if (a.line !== b.line) continue;
      const d = Math.hypot(b.p[0] - a.p[0], b.p[2] - a.p[2]);
      if (d > 45 || d < 4) continue;
      const r = [Math.cos(a.yaw), -Math.sin(a.yaw)];
      for (const off of [-0.8, 0, 0.8]) {
        const sag = 0.25 + d * 0.012;
        let prev = null;
        for (let k = 0; k <= 8; k++) {
          const t = k / 8, y = a.p[1] + (b.p[1] - a.p[1]) * t - sag * 4 * t * (1 - t);
          const q = [a.p[0] + (b.p[0] - a.p[0]) * t + r[0] * off, y, a.p[2] + (b.p[2] - a.p[2]) * t + r[1] * off];
          if (prev) { m.quad(prev, q, [q[0], q[1] - 0.025, q[2]], [prev[0], prev[1] - 0.025, prev[2]], [0.05, 0.05, 0.05, 1]); }
          prev = q;
        }
      }
    }
  }

  // ---------------------------------------------------------------- grass and shrubs round the camera
  // One tuft of grass (a few curved blades) and one low shrub, drawn thousands of times: each copy gets a place on
  // the ground, a size, a turn and a tint. The copies are scattered again when the camera has moved on.
  const veg = { vaoG: null, vaoS: null, instG: null, instS: null, nG: 0, nS: 0, cx: 1e9, cz: 1e9, map: null, cntG: 0, cntS: 0 };
  function tuftGeometry() {
    const d = [];
    const push = (p, n, c) => d.push(p[0], p[1], p[2], n[0], n[1], n[2], c[0], c[1], c[2], 1);
    for (let b = 0; b < 7; b++) {
      const a = b / 7 * Math.PI * 2 + rnd(b) * 0.8, lean = 0.12 + rnd(b + 9) * 0.25, w = 0.035, h = 0.75 + rnd(b + 3) * 0.45;
      const dx = Math.cos(a), dz = Math.sin(a), px = -dz * w, pz = dx * w, ox = dx * 0.06, oz = dz * 0.06;
      const nrm = [dx * 0.5, 0.85, dz * 0.5], root = [0.18, 0.26, 0.09], mid = [0.34, 0.47, 0.17], tip = [0.62, 0.62, 0.3];
      const P = (t, s) => [ox + dx * lean * h * t * t + px * s * (1 - t), h * t, oz + dz * lean * h * t * t + pz * s * (1 - t)];
      push(P(0, -1), nrm, root); push(P(0, 1), nrm, root); push(P(0.5, 1), nrm, mid);
      push(P(0, -1), nrm, root); push(P(0.5, 1), nrm, mid); push(P(0.5, -1), nrm, mid);
      push(P(0.5, -1), nrm, mid); push(P(0.5, 1), nrm, mid); push(P(1, 0), nrm, tip);
    }
    return new Float32Array(d);
  }
  function shrubGeometry() {
    const d = [];
    const push = (p, n, c) => d.push(p[0], p[1], p[2], n[0], n[1], n[2], c[0], c[1], c[2], 1);
    for (let blob = 0; blob < 3; blob++) {
      const cx = (rnd(blob) - 0.5) * 0.7, cz = (rnd(blob + 4) - 0.5) * 0.7, r = 0.45 + rnd(blob + 8) * 0.2;
      const pts = ICO.v.map((p, i) => [cx + p[0] * r * (0.8 + 0.35 * rnd(i + blob * 50)), Math.max(0, 0.35 + p[1] * r * 0.75), cz + p[2] * r * (0.8 + 0.35 * rnd(i * 3 + blob))]);
      for (const f of ICO.f) for (const k of f) {
        const p = pts[k], n = ICO.v[k], sh = 0.55 + 0.45 * (n[1] * 0.5 + 0.5);
        push(p, n, [0.2 * sh, 0.3 * sh, 0.12 * sh]);
      }
    }
    return new Float32Array(d);
  }
  function instancedVao(geo, inst) {
    const vao = gl.createVertexArray(), vb = gl.createBuffer();
    gl.bindVertexArray(vao);
    gl.bindBuffer(gl.ARRAY_BUFFER, vb); gl.bufferData(gl.ARRAY_BUFFER, geo, gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 40, 0);
    gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 3, gl.FLOAT, false, 40, 12);
    gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 4, gl.FLOAT, false, 40, 24);
    gl.bindBuffer(gl.ARRAY_BUFFER, inst);
    gl.enableVertexAttribArray(5); gl.vertexAttribPointer(5, 4, gl.FLOAT, false, 32, 0); gl.vertexAttribDivisor(5, 1);
    gl.enableVertexAttribArray(6); gl.vertexAttribPointer(6, 4, gl.FLOAT, false, 32, 16); gl.vertexAttribDivisor(6, 1);
    gl.bindVertexArray(null);
    return vao;
  }
  // a road nearby (grass does not grow on it): any road point within reach of (x, z)
  function nearRoad(x, z, roadIdx, pad) {
    const cell = roadIdx.get(((Math.floor(x / 16)) * 73856093) ^ ((Math.floor(z / 16)) * 19349663));
    if (!cell) return false;
    for (const r of cell) { const dx = x - r[0], dz = z - r[1]; if (dx * dx + dz * dz < (r[2] + pad) * (r[2] + pad)) return true; }
    return false;
  }
  function roadIndex(info) {
    const idx = new Map();
    const add = (x, z, half) => {
      for (let gx = Math.floor((x - half - 4) / 16); gx <= Math.floor((x + half + 4) / 16); gx++)
        for (let gz = Math.floor((z - half - 4) / 16); gz <= Math.floor((z + half + 4) / 16); gz++) {
          const k = (gx * 73856093) ^ (gz * 19349663); if (!idx.has(k)) idx.set(k, []); idx.get(k).push([x, z, half]);
        }
    };
    for (const r of info.roads) {
      const n = r.p.length / 3, half = r.w / 2 + (r.type === 'town' ? 1.6 : 0.4);
      for (let i = 0; i + 1 < n; i++) {
        const ax = r.p[i * 3], az = r.p[i * 3 + 2], bx = r.p[i * 3 + 3], bz = r.p[i * 3 + 5], l = Math.hypot(bx - ax, bz - az), steps = Math.max(1, Math.ceil(l / 1.5));
        for (let s = 0; s < steps; s++) add(ax + (bx - ax) * s / steps, az + (bz - az) * s / steps, half);
      }
    }
    for (const p of info.props) if (p.k === 'house' || p.k === 'church' || p.k === 'campanile' || p.k === 'garage' || p.k === 'grandstand') add(p.x, p.z, Math.max(p.w, p.d) * 0.75);
    return idx;
  }
  // scatter the tufts round (cx, cz): a jittered grid, only on grassy, not too steep ground away from roads and buildings
  function scatter(cx, cz, radius, density) {
    const map = current;
    if (!map.roadIdx) map.roadIdx = roadIndex(map.info);
    const G = [], Sh = [], step = 1 / Math.sqrt(density);
    const x0 = Math.floor((cx - radius) / step), x1 = Math.ceil((cx + radius) / step), z0 = Math.floor((cz - radius) / step), z1 = Math.ceil((cz + radius) / step);
    for (let gx = x0; gx <= x1; gx++) for (let gz = z0; gz <= z1; gz++) {
      const h1 = rnd(gx * 7919 + gz * 104729), h2 = rnd(gx * 104729 + gz * 7919 + 17);
      const x = (gx + h1) * step, z = (gz + h2) * step;
      const dx = x - cx, dz = z - cz;
      if (dx * dx + dz * dz > radius * radius) continue;
      const [sf, ny] = surfaceAt(x, z);
      if (sf !== 3 || ny < 0.82) continue;
      // clumped: meadows with bare patches between them
      const clump = rnd(Math.floor(x / 5) * 31 + Math.floor(z / 5) * 57);
      if (clump < 0.18) continue;
      if (nearRoad(x, z, map.roadIdx, 0.3)) continue;
      const y = heightAt(x, z) - 0.02, h3 = rnd(gx * 31 + gz * 17 + 5);
      if (h3 < 0.045 && !nearRoad(x, z, map.roadIdx, 2.5)) Sh.push(x, y, z, 0.7 + h3 * 9, h3 * 400, 0.85 + h1 * 0.3, 0, 0);
      else G.push(x, y, z, 0.28 + h3 * 0.42 * clump, h2 * 6.283, 0.8 + h1 * 0.45, 0, 0);
    }
    return { g: new Float32Array(G), s: new Float32Array(Sh) };
  }
  function updateVegetation(cam, radius, density) {
    if (!current || !grid || !radius) { veg.nG = veg.nS = 0; return; }
    if (!veg.vaoG) {
      veg.instG = gl.createBuffer(); veg.instS = gl.createBuffer();
      const tg = tuftGeometry(), sg = shrubGeometry();
      veg.cntG = tg.length / 10; veg.cntS = sg.length / 10;
      veg.vaoG = instancedVao(tg, veg.instG); veg.vaoS = instancedVao(sg, veg.instS);
    }
    if (veg.map === current.id && Math.hypot(cam[0] - veg.cx, cam[2] - veg.cz) < radius * 0.18 && veg.r === radius) return;
    veg.map = current.id; veg.cx = cam[0]; veg.cz = cam[2]; veg.r = radius;
    const s = scatter(cam[0], cam[2], radius, density);
    gl.bindBuffer(gl.ARRAY_BUFFER, veg.instG); gl.bufferData(gl.ARRAY_BUFFER, s.g, gl.DYNAMIC_DRAW); veg.nG = s.g.length / 8;
    gl.bindBuffer(gl.ARRAY_BUFFER, veg.instS); gl.bufferData(gl.ARRAY_BUFFER, s.s, gl.DYNAMIC_DRAW); veg.nS = s.s.length / 8;
  }

  // ---------------------------------------------------------------- loading and drawing
  const cache = {};
  let current = null, loading = null, wanted = null, curInfo = null;

  function load(id) {
    wanted = id || null;
    if (!id) { current = null; grid = null; return; }
    if (current && current.id === id) return;
    if (cache[id]) { current = cache[id]; grid = current.grid; return; }
    if (loading === id) return;
    loading = id;
    Promise.all([fetch('/api/map/' + id).then(r => r.json()), fetch('/api/map/' + id + '/terrain').then(r => r.arrayBuffer())]).then(([info, bytes]) => {
      const terrain = buildTerrain(info, bytes);
      const solid = new Mesh(), glow = new Mesh();
      tunnelLights = []; mapLights = []; signalHeads = []; poles = [];
      curInfo = info;
      // how many roads meet at each junction (crossings and stop lines go where three or more do)
      if (info.junctions) { info.degree = new Int32Array(info.junctions.length / 3); for (const r of info.roads) { if (r.a >= 0) info.degree[r.a]++; if (r.b >= 0) info.degree[r.b]++; } }
      buildRoads(info, solid);
      buildProps(info, solid, glow);
      let water = null;
      if (info.water !== null) {
        const w = new Mesh(), R = 4000, y = info.water;
        w.quad([-R, y, -R], [-R, y, R], [R, y, R], [R, y, -R], [0.12, 0.36, 0.52, 0.78]);
        water = w.upload();
      }
      const map = { id, info, grid, terrain, solid: solid.upload(), glow: glow.upload(), water, props: info.props.length, lights: mapLights, signals: signalHeads };
      cache[id] = map;
      loading = null;
      // the player may have left this map while it was loading
      if (wanted === id) { current = map; grid = map.grid; } else if (current) grid = current.grid; else grid = null;
    });
  }

  function drawMesh(mesh, mode) {
    if (!mesh || !mesh.count) return;
    gl.bindVertexArray(mesh.vao);
    if (mode >= 0) gl.uniform1i(U.mode, mode);
    gl.drawElements(gl.TRIANGLES, mesh.count, gl.UNSIGNED_INT, 0);
  }

  return {
    load,
    get active() { return !!current; },
    get loading() { return !!loading; },
    get id() { return current ? current.id : null; },
    get stats() { return current ? { props: current.props, terrain: current.terrain.count / 3, solid: current.solid.count / 3, roads: current.info.roads.length, grass: veg.nG, shrubs: veg.nS } : null; },
    heightAt, surfaceAt, updateVegetation,
    get night() { return !!(current && current.info.sky === 'night'); },
    get left() { return !!(current && current.info.left); },
    /** the map's region (it, jp, ru, ae, ...) and whether it is a race track: what the player wears there */
    get region() { return current ? current.info.region || '' : ''; },
    get sky() { return current ? current.info.sky || 'day' : 'day'; },
    get racetrack() { return !!(current && current.info.track); },
    lights() { return current ? current.lights : []; },
    signals() { return current ? current.signals : []; },
    drawOpaque() { if (!current) return; drawMesh(current.terrain, 4); drawMesh(current.solid, 4); drawMesh(current.glow, 2); },
    // the scenery that casts shadows (depth only, with whatever program is bound)
    drawCasters() { if (!current) return; drawMesh(current.terrain, -1); drawMesh(current.solid, -1); },
    drawVegetation() {
      if (!current || !veg.vaoG) return;
      gl.uniform1i(U.mode, 13);
      if (veg.nG) { gl.bindVertexArray(veg.vaoG); gl.drawArraysInstanced(gl.TRIANGLES, 0, veg.cntG, veg.nG); }
      if (veg.nS) { gl.bindVertexArray(veg.vaoS); gl.drawArraysInstanced(gl.TRIANGLES, 0, veg.cntS, veg.nS); }
      gl.bindVertexArray(null);
    },
    drawWater() { if (!current || !current.water) return; drawMesh(current.water, 9); },
  };
})();
window.MapView = MapView;
