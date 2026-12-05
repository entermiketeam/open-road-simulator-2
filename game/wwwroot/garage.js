'use strict';
// The workshop round the car in the main menu, the car selection and the livery editor.
// A real room built from geometry once, uploaded to the graphics card once and then only drawn: a sealed
// concrete slab (shaded in the fragment shader), painted block walls, steel roof beams with light panels,
// a roller door, windows high up the side walls, and the kit of a working garage along the walls.
// The car stands at the origin facing +z. Its lights (positions below) also light the car, and the shader's
// reflection model of the room (envRoom) uses the same panel and window layout, so what the paint reflects
// is what is actually there.
const Garage = (() => {
  const ROOM = { x0: -9, x1: 9, z0: -8, z1: 9, h: 4.6, panelY: 4.25 };
  // ceiling light panels (two rows of three) and the daylight from the side windows
  const LIGHTS = [];
  for (const x of [-1.7, 1.7]) for (const z of [-3.2, 0, 3.2]) LIGHTS.push({ p: [x, ROOM.panelY - 0.05, z], c: [27, 25.5, 23.5] });
  LIGHTS.push({ p: [-8.4, 3.1, 0], c: [9, 10.5, 12.5] }, { p: [8.4, 3.1, 0], c: [9, 10.5, 12.5] });
  const LP = new Float32Array(24), LC = new Float32Array(24);
  LIGHTS.forEach((l, i) => { LP.set(l.p, i * 3); LC.set(l.c, i * 3); });

  let G = null;
  const C = {
    enamelRed: [0.6, 0.05, 0.04, 1], steelGrey: [0.42, 0.43, 0.45, 1], darkSteel: [0.14, 0.145, 0.15, 1], liftBlue: [0.1, 0.24, 0.48, 1], rackBlue: [0.08, 0.2, 0.45, 1],
    rackOrange: [0.85, 0.36, 0.05, 1], yellow: [0.88, 0.68, 0.06, 1], black: [0.025, 0.025, 0.028, 1], wood: [0.46, 0.31, 0.18, 1], card: [0.55, 0.42, 0.27, 1],
    chrome: [0.9, 0.9, 0.92, 1], white: [0.82, 0.82, 0.8, 1], wallLow: [0.17, 0.2, 0.24, 1], wallHigh: [0.72, 0.72, 0.69, 1], ceiling: [0.2, 0.2, 0.21, 1], beam: [0.26, 0.27, 0.29, 1],
    rubber: [0.04, 0.04, 0.042, 1], green: [0.12, 0.35, 0.18, 1], board: [0.58, 0.47, 0.32, 1],
  };

  // ---- small geometry helpers (axis-aligned boxes, upright and lying cylinders, rings)
  function bx(b, x0, y0, z0, x1, y1, z1, col, mt) {
    b.mt = mt || MT.plastic;
    const p = [[x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0], [x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1]];
    [[0, 1, 2, 3], [5, 4, 7, 6], [4, 0, 3, 7], [1, 5, 6, 2], [3, 2, 6, 7], [4, 5, 1, 0]].forEach(q => b.quad(p[q[0]], p[q[1]], p[q[2]], p[q[3]], col));
  }
  // a cylinder along an axis ('x', 'y' or 'z'), smooth sides, flat caps
  function cyl(b, c, axis, r, h, seg, col, mt, capCol) {
    b.mt = mt || MT.plastic;
    const at = (a, s) => {
      const u = Math.cos(a) * r, v = Math.sin(a) * r, d = s * h / 2;
      return axis === 'y' ? [c[0] + u, c[1] + d, c[2] + v] : axis === 'x' ? [c[0] + d, c[1] + u, c[2] + v] : [c[0] + u, c[1] + v, c[2] + d];
    };
    const nAt = a => axis === 'y' ? [Math.cos(a), 0, Math.sin(a)] : axis === 'x' ? [0, Math.cos(a), Math.sin(a)] : [Math.cos(a), Math.sin(a), 0];
    for (let i = 0; i < seg; i++) {
      const a0 = i / seg * Math.PI * 2, a1 = (i + 1) / seg * Math.PI * 2;
      b.quadN(at(a0, -1), at(a1, -1), at(a1, 1), at(a0, 1), nAt(a0), nAt(a1), nAt(a1), nAt(a0), col);
      for (const s of [-1, 1]) b.tri(axis === 'y' ? [c[0], c[1] + s * h / 2, c[2]] : axis === 'x' ? [c[0] + s * h / 2, c[1], c[2]] : [c[0], c[1], c[2] + s * h / 2], at(a0, s), at(a1, s), capCol || col);
    }
  }
  // a tyre lying with its axis along 'axis': rounded tread, sidewalls, the bead opening
  function tyre(b, c, axis, R, w, seg) {
    b.mt = MT.rubber;
    const prof = [[0.62, -0.42], [0.8, -0.5], [0.95, -0.42], [1, -0.25], [1, 0.25], [0.95, 0.42], [0.8, 0.5], [0.62, 0.42]];
    const P = (a, k) => {
      const r = prof[k][0] * R, d = prof[k][1] * w, u = Math.cos(a) * r, v = Math.sin(a) * r;
      return axis === 'x' ? [c[0] + d, c[1] + u, c[2] + v] : axis === 'y' ? [c[0] + u, c[1] + d, c[2] + v] : [c[0] + u, c[1] + v, c[2] + d];
    };
    for (let i = 0; i < seg; i++) {
      const a0 = i / seg * Math.PI * 2, a1 = (i + 1) / seg * Math.PI * 2;
      for (let k = 0; k + 1 < prof.length; k++) b.quad(P(a0, k), P(a1, k), P(a1, k + 1), P(a0, k + 1), k >= 2 && k <= 4 ? [0.05, 0.05, 0.052, 1] : C.rubber);
    }
  }
  // hazard paint: alternating yellow and black bands up a post
  function hazard(b, x0, z0, x1, z1, y0, y1) {
    for (let y = y0, k = 0; y < y1 - 1e-4; y += 0.1, k++) bx(b, x0, y, z0, x1, Math.min(y1, y + 0.1), z1, k & 1 ? C.black : C.yellow, MT.enamel);
  }

  function room(G) {
    const { x0, x1, z0, z1, h } = ROOM;
    // the slab (the shader paints its concrete, joints, stains and bay lines)
    G.floor.mt = [0.6, 0, 0, 1];
    G.floor.quad([x0, 0, z0], [x1, 0, z0], [x1, 0, z1], [x0, 0, z1], [1, 1, 1, 1]);
    // walls: a dark painted band at the bottom, light painted block above
    const wall = (a, bb, c, d, col) => { G.wall.mt = [0.8, 0, 0, 1]; G.wall.quad(a, bb, c, d, col); };
    const band = 1.15;
    for (const [ya, yb, col] of [[0, band, C.wallLow], [band, h, C.wallHigh]]) {
      wall([x0, ya, z0], [x1, ya, z0], [x1, yb, z0], [x0, yb, z0], col);
      wall([x0, ya, z0], [x0, ya, z1], [x0, yb, z1], [x0, yb, z0], col);
      wall([x1, ya, z0], [x1, ya, z1], [x1, yb, z1], [x1, yb, z0], col);
      wall([x0, ya, z1], [x1, ya, z1], [x1, yb, z1], [x0, yb, z1], col);
    }
    // a skirting strip where the walls meet the floor
    bx(G.solid, x0, 0, z0, x1, 0.1, z0 + 0.02, C.darkSteel, MT.painted);
    bx(G.solid, x0, 0, z0, x0 + 0.02, 0.1, z1, C.darkSteel, MT.painted);
    bx(G.solid, x1 - 0.02, 0, z0, x1, 0.1, z1, C.darkSteel, MT.painted);
    // the ceiling and its steel I-beams
    G.solid.mt = [0.85, 0, 0, 1];
    G.solid.quad([x0, h, z0], [x0, h, z1], [x1, h, z1], [x1, h, z0], C.ceiling);
    for (let z = -7.5; z <= 7.5; z += 3) {
      bx(G.solid, x0, h - 0.36, z - 0.09, x1, h - 0.34, z + 0.09, C.beam, MT.painted);
      bx(G.solid, x0, h - 0.34, z - 0.008, x1, h - 0.02, z + 0.008, C.beam, MT.painted);
      bx(G.solid, x0, h - 0.02, z - 0.09, x1, h, z + 0.09, C.beam, MT.painted);
    }
    // conduits and a cable tray along the room
    for (const x of [-4.2, 4.2]) cyl(G.solid, [x, h - 0.42, 0.5], 'z', 0.025, 17, 8, [0.55, 0.56, 0.58, 1], MT.steel);
    bx(G.solid, 3.6, h - 0.5, z0, 3.9, h - 0.46, z1, [0.5, 0.51, 0.53, 1], MT.steel);
    // the light panels: a white steel housing hanging on two chains, a glowing diffuser underneath
    for (const l of LIGHTS.slice(0, 6)) {
      const [x, , z] = l.p, y = ROOM.panelY;
      bx(G.solid, x - 0.15, y, z - 0.8, x + 0.15, y + 0.09, z + 0.8, C.white, MT.enamel);
      for (const dz of [-0.6, 0.6]) bx(G.solid, x - 0.006, y + 0.09, z + dz - 0.006, x + 0.006, h - 0.36, z + dz + 0.006, C.darkSteel, MT.steel);
      G.glow.quad([x - 0.13, y - 0.002, z - 0.78], [x + 0.13, y - 0.002, z - 0.78], [x + 0.13, y - 0.002, z + 0.78], [x - 0.13, y - 0.002, z + 0.78], [1, 0.97, 0.9, 1]);
    }
    // windows high up both long walls (where the room's reflections put them), frames and sills
    for (const x of [x0, x1]) {
      const s = x < 0 ? 1 : -1;
      for (let z = -6; z <= 6; z += 3) {
        G.glow.quad([x + s * 0.03, 2.6, z - 0.8], [x + s * 0.03, 2.6, z + 0.8], [x + s * 0.03, 3.5, z + 0.8], [x + s * 0.03, 3.5, z - 0.8], [0.78, 0.86, 0.96, 1]);
        bx(G.solid, Math.min(x, x + s * 0.12), 2.52, z - 0.86, Math.max(x, x + s * 0.12), 2.6, z + 0.86, C.white, MT.painted);
        for (const dz of [-0.84, -0.27, 0.27, 0.84]) bx(G.solid, Math.min(x, x + s * 0.07), 2.6, z + dz - 0.025, Math.max(x, x + s * 0.07), 3.5, z + dz + 0.025, C.darkSteel, MT.painted);
        for (const y of [2.6, 3.05, 3.5]) bx(G.solid, Math.min(x, x + s * 0.07), y - 0.025, z - 0.86, Math.max(x, x + s * 0.07), y + 0.025, z + 0.86, C.darkSteel, MT.painted);
      }
    }
    // the roller door in the front wall: guides, a header box, ribbed slats, a bottom bar with a handle
    const dw = 2.6, dh = 3.3, dz = z1 - 0.05;
    for (const sx of [-1, 1]) { bx(G.solid, sx * dw - 0.08, 0, dz - 0.1, sx * dw + 0.08, dh + 0.1, z1, C.darkSteel, MT.painted); hazard(G.solid, sx * dw - 0.09, dz - 0.11, sx * dw + 0.09, z1, 0, 1.0); }
    bx(G.solid, -dw - 0.1, dh, dz - 0.45, dw + 0.1, dh + 0.5, z1, [0.3, 0.31, 0.33, 1], MT.painted);
    for (let y = 0.05; y < dh; y += 0.11) {
      bx(G.solid, -dw + 0.08, y, dz - 0.02, dw - 0.08, y + 0.11, dz, [0.62, 0.64, 0.66, 1], [0.38, 0.6, 0.2, 1]);
      bx(G.solid, -dw + 0.08, y + 0.095, dz - 0.035, dw - 0.08, y + 0.11, dz - 0.02, [0.5, 0.52, 0.54, 1], [0.38, 0.6, 0.2, 1]);
    }
    bx(G.solid, -dw + 0.08, 0, dz - 0.06, dw - 0.08, 0.07, dz, C.darkSteel, MT.steel);
    bx(G.solid, -0.25, 0.9, dz - 0.07, 0.25, 0.94, dz - 0.03, C.chrome, MT.chrome);
    // a pedestrian door with its frame, kick plate and lever handle
    bx(G.solid, 5.0, 0, z1 - 0.06, 6.05, 2.15, z1, [0.2, 0.26, 0.32, 1], MT.painted);
    bx(G.solid, 4.92, 0, z1 - 0.09, 5.0, 2.23, z1, C.darkSteel, MT.painted); bx(G.solid, 6.05, 0, z1 - 0.09, 6.13, 2.23, z1, C.darkSteel, MT.painted); bx(G.solid, 4.92, 2.15, z1 - 0.09, 6.13, 2.23, z1, C.darkSteel, MT.painted);
    bx(G.solid, 5.05, 0.02, z1 - 0.075, 6.0, 0.3, z1 - 0.06, [0.6, 0.61, 0.63, 1], MT.satin);
    bx(G.solid, 5.85, 1.0, z1 - 0.13, 5.88, 1.04, z1 - 0.06, C.chrome, MT.chrome); bx(G.solid, 5.72, 1.0, z1 - 0.13, 5.88, 1.025, z1 - 0.11, C.chrome, MT.chrome);
    // an illuminated exit sign over it
    bx(G.solid, 5.3, 2.4, z1 - 0.06, 5.75, 2.58, z1, C.white, MT.plastic);
    G.glow.quad([5.32, 2.42, z1 - 0.062], [5.73, 2.42, z1 - 0.062], [5.73, 2.56, z1 - 0.062], [5.32, 2.56, z1 - 0.062], [0.15, 0.75, 0.3, 1]);
    // a floor drain grate in front of the car
    bx(G.solid, -0.5, 0, 5.6, 0.5, 0.006, 5.9, C.darkSteel, MT.steel);
    G.solid.mt = MT.cavity;
    for (let x = -0.46; x < 0.46; x += 0.04) G.solid.quad([x, 0.0065, 5.62], [x + 0.022, 0.0065, 5.62], [x + 0.022, 0.0065, 5.88], [x, 0.0065, 5.88], [0.01, 0.01, 0.01, 1]);
  }

  // the back wall: workbench, pegboard with tools, tool chests, a tall cabinet, heavy shelving
  function backWall(G) {
    const S = G.solid, zw = ROOM.z0;
    // workbench: steel frame, thick wooden top, lower shelf, a drawer unit
    const bx0 = -6.6, bx1 = -2.4, bz0 = zw + 0.02, bz1 = zw + 0.78;
    for (const x of [bx0 + 0.05, bx1 - 0.1]) for (const z of [bz0 + 0.05, bz1 - 0.1]) bx(S, x, 0, z, x + 0.05, 0.88, z + 0.05, C.darkSteel, MT.painted);
    bx(S, bx0, 0.86, bz0, bx1, 0.88, bz1, C.darkSteel, MT.painted);
    bx(S, bx0 - 0.02, 0.88, bz0, bx1 + 0.02, 0.94, bz1 + 0.03, C.wood, MT.wood);
    bx(S, bx0 + 0.05, 0.18, bz0 + 0.05, bx1 - 0.05, 0.2, bz1 - 0.05, C.darkSteel, MT.painted);
    bx(S, bx1 - 0.9, 0.2, bz0 + 0.06, bx1 - 0.12, 0.84, bz1 - 0.05, C.steelGrey, MT.painted);
    for (let k = 0; k < 3; k++) {
      const y = 0.25 + k * 0.2;
      bx(S, bx1 - 0.88, y, bz1 - 0.05, bx1 - 0.14, y + 0.18, bz1 - 0.035, [0.48, 0.49, 0.51, 1], MT.painted);
      bx(S, bx1 - 0.65, y + 0.12, bz1 - 0.035, bx1 - 0.37, y + 0.135, bz1 - 0.015, C.chrome, MT.chrome);
    }
    // vice and bench grinder on the top, a toolbox and a drill
    bx(S, -6.35, 0.94, bz1 - 0.2, -6.05, 0.99, bz1 - 0.02, C.liftBlue, MT.enamel);
    bx(S, -6.3, 0.99, bz1 - 0.16, -6.1, 1.08, bz1 - 0.1, C.liftBlue, MT.enamel);
    bx(S, -6.3, 0.99, bz1 - 0.06, -6.1, 1.08, bz1 + 0.02, C.liftBlue, MT.enamel);
    cyl(S, [-6.2, 1.05, bz1 + 0.12], 'z', 0.012, 0.3, 8, C.chrome, MT.chrome);
    cyl(S, [-3.1, 1.05, zw + 0.45], 'x', 0.07, 0.22, 16, [0.2, 0.35, 0.25, 1], MT.enamel);
    for (const sx of [-1, 1]) { cyl(S, [-3.1 + sx * 0.17, 1.05, zw + 0.45], 'x', 0.075, 0.03, 18, [0.5, 0.48, 0.45, 1], [0.9, 0, 0, 1]); bx(S, -3.1 + sx * 0.17 - 0.03, 1.0, zw + 0.36, -3.1 + sx * 0.17 + 0.03, 1.14, zw + 0.5, [0.25, 0.4, 0.3, 1], MT.enamel); }
    bx(S, -3.2, 0.94, zw + 0.4, -3.0, 0.98, zw + 0.5, C.darkSteel, MT.painted);
    bx(S, -4.9, 0.94, zw + 0.25, -4.4, 1.12, zw + 0.5, C.enamelRed, MT.enamel);
    bx(S, -4.88, 1.12, zw + 0.36, -4.42, 1.14, zw + 0.39, C.black, MT.plastic);
    bx(S, -3.9, 0.94, zw + 0.55, -3.72, 1.12, zw + 0.62, [0.85, 0.55, 0.05, 1], MT.enamel);
    bx(S, -3.9, 1.08, zw + 0.55, -3.65, 1.14, zw + 0.75, [0.85, 0.55, 0.05, 1], MT.enamel);
    // pegboard: a board full of real holes and tools hanging on it
    const pz = zw + 0.015;
    bx(S, bx0, 1.05, zw, bx1, 2.25, pz, C.board, MT.card);
    S.mt = MT.cavity;
    for (let y = 1.09; y < 2.22; y += 0.06) for (let x = bx0 + 0.04; x < bx1 - 0.02; x += 0.06) S.quad([x, y, pz + 0.0005], [x + 0.012, y, pz + 0.0005], [x + 0.012, y + 0.012, pz + 0.0005], [x, y + 0.012, pz + 0.0005], [0.06, 0.05, 0.04, 1]);
    // spanners in a row, smallest first
    for (let k = 0; k < 12; k++) {
      const x = -6.4 + k * 0.075, l = 0.12 + k * 0.012;
      bx(S, x, 2.1 - l, pz, x + 0.012 + k * 0.0012, 2.1, pz + 0.008, C.chrome, MT.chrome);
      bx(S, x - 0.008, 2.1 - l - 0.025, pz, x + 0.02 + k * 0.0012, 2.1 - l, pz + 0.01, C.chrome, MT.chrome);
    }
    // screwdrivers with coloured handles
    const hc = [[0.75, 0.08, 0.05, 1], [0.95, 0.7, 0.05, 1], [0.1, 0.3, 0.7, 1]];
    for (let k = 0; k < 9; k++) {
      const x = -5.3 + k * 0.07;
      bx(S, x, 1.85, pz, x + 0.024, 1.97, pz + 0.024, hc[k % 3], MT.gloss);
      bx(S, x + 0.009, 1.7 + (k % 3) * 0.03, pz + 0.009, x + 0.015, 1.85, pz + 0.015, C.chrome, MT.chrome);
    }
    // hammers, pliers, a hacksaw, a coil of air line
    for (let k = 0; k < 3; k++) {
      const x = -4.4 + k * 0.18;
      bx(S, x, 1.45, pz, x + 0.025, 1.78, pz + 0.025, C.wood, MT.wood);
      bx(S, x - 0.05, 1.78, pz, x + 0.075, 1.82, pz + 0.035, C.darkSteel, MT.steel);
    }
    for (let k = 0; k < 4; k++) {
      const x = -3.7 + k * 0.1;
      bx(S, x, 1.5, pz, x + 0.014, 1.68, pz + 0.012, hc[(k + 1) % 3], MT.gloss); bx(S, x + 0.03, 1.5, pz, x + 0.044, 1.68, pz + 0.012, hc[(k + 1) % 3], MT.gloss);
      bx(S, x + 0.005, 1.68, pz, x + 0.04, 1.76, pz + 0.014, C.steelGrey, MT.steel);
    }
    bx(S, -3.2, 1.9, pz, -2.65, 1.92, pz + 0.01, C.darkSteel, MT.steel); bx(S, -3.2, 1.92, pz, -3.17, 2.05, pz + 0.012, C.enamelRed, MT.enamel); bx(S, -2.68, 1.92, pz, -2.65, 2.05, pz + 0.012, C.enamelRed, MT.enamel);
    bx(S, -3.2, 2.03, pz, -2.65, 2.05, pz + 0.012, C.enamelRed, MT.enamel);
    // a shop lamp over the bench
    bx(S, bx0 + 0.2, 2.5, zw + 0.05, bx1 - 0.2, 2.56, zw + 0.25, C.white, MT.enamel);
    G.glow.quad([bx0 + 0.25, 2.498, zw + 0.08], [bx1 - 0.25, 2.498, zw + 0.08], [bx1 - 0.25, 2.498, zw + 0.22], [bx0 + 0.25, 2.498, zw + 0.22], [1, 0.97, 0.9, 1]);

    // the big rolling tool chest: lower cabinet with drawers, top box with a lid, casters
    const tx0 = -1.9, tx1 = -0.25, tz0 = zw + 0.04, tz1 = zw + 0.66;
    bx(S, tx0, 0.12, tz0, tx1, 1.02, tz1, C.enamelRed, MT.enamel);
    const drawers = [0.17, 0.17, 0.12, 0.12, 0.1, 0.1];
    let y = 0.15;
    for (const dh of drawers) {
      bx(S, tx0 + 0.03, y, tz1, tx1 - 0.03, y + dh - 0.012, tz1 + 0.012, C.enamelRed, MT.enamel);
      bx(S, tx0 + 0.06, y + dh - 0.045, tz1 + 0.012, tx1 - 0.06, y + dh - 0.03, tz1 + 0.03, C.chrome, MT.chrome);
      y += dh;
    }
    bx(S, tx0, 1.02, tz0, tx1, 1.05, tz1 + 0.02, C.black, MT.rubber);
    bx(S, tx0 + 0.05, 1.05, tz0 + 0.04, tx1 - 0.05, 1.52, tz1 - 0.08, C.enamelRed, MT.enamel);
    for (let k = 0; k < 4; k++) {
      const yy = 1.08 + k * 0.08;
      bx(S, tx0 + 0.08, yy, tz1 - 0.08, tx1 - 0.08, yy + 0.07, tz1 - 0.07, C.enamelRed, MT.enamel);
      bx(S, tx0 + 0.3, yy + 0.045, tz1 - 0.07, tx1 - 0.3, yy + 0.055, tz1 - 0.055, C.chrome, MT.chrome);
    }
    bx(S, tx0 + 0.04, 1.52, tz0 + 0.03, tx1 - 0.04, 1.6, tz1 - 0.07, C.enamelRed, MT.enamel);
    for (const x of [tx0 + 0.1, tx1 - 0.1]) for (const z of [tz0 + 0.1, tz1 - 0.1]) { cyl(S, [x, 0.055, z], 'x', 0.05, 0.035, 12, C.black, MT.rubber); bx(S, x - 0.03, 0.09, z - 0.03, x + 0.03, 0.12, z + 0.03, C.steelGrey, MT.steel); }
    bx(S, tx1 + 0.01, 0.6, tz0 + 0.1, tx1 + 0.04, 0.63, tz1 - 0.1, C.chrome, MT.chrome);
    // a tall locker beside it
    bx(S, 0.0, 0, zw + 0.02, 1.1, 2.0, zw + 0.55, [0.36, 0.38, 0.4, 1], MT.painted);
    bx(S, 0.545, 0.05, zw + 0.55, 0.555, 1.95, zw + 0.556, C.black, MT.plastic);
    for (const x of [0.45, 0.65]) bx(S, x, 0.95, zw + 0.555, x + 0.02, 1.15, zw + 0.575, C.chrome, MT.chrome);
    for (let k = 0; k < 4; k++) for (const x of [0.1, 0.65]) bx(S, x, 1.7 + k * 0.04, zw + 0.553, x + 0.35, 1.715 + k * 0.04, zw + 0.556, C.black, MT.plastic);
    // a wall clock and a framed print (plain shapes, no brands)
    cyl(S, [-1.0, 3.05, zw + 0.03], 'z', 0.18, 0.04, 28, C.white, MT.enamel, [0.95, 0.95, 0.93, 1]);
    bx(S, -1.006, 3.05, zw + 0.052, -0.994, 3.17, zw + 0.056, C.black, MT.plastic); bx(S, -1.0, 3.044, zw + 0.052, -0.92, 3.056, zw + 0.056, C.black, MT.plastic);
    bx(S, 1.6, 1.6, zw, 2.6, 2.4, zw + 0.03, C.black, MT.gloss);
    bx(S, 1.65, 1.65, zw + 0.03, 2.55, 2.35, zw + 0.032, [0.92, 0.9, 0.85, 1], MT.card);
    bx(S, 1.7, 1.9, zw + 0.032, 2.5, 1.98, zw + 0.034, C.enamelRed, MT.card);
    bx(S, 1.7, 2.02, zw + 0.032, 2.3, 2.06, zw + 0.034, C.liftBlue, MT.card);
    bx(S, 1.78, 1.72, zw + 0.032, 1.92, 1.86, zw + 0.034, C.black, MT.card); bx(S, 2.28, 1.72, zw + 0.032, 2.42, 1.86, zw + 0.034, C.black, MT.card);

    // heavy-duty racking: blue uprights, orange beams, boxes, oil cans, spare tyres on top
    const r0 = 3.0, r1 = 8.0, rz0 = zw + 0.05, rz1 = zw + 0.95;
    for (let x = r0; x <= r1 + 0.01; x += 2.5) for (const z of [rz0, rz1 - 0.08]) bx(S, x, 0, z, x + 0.08, 3.6, z + 0.08, C.rackBlue, MT.enamel);
    const levels = [0.15, 1.1, 2.05, 3.0];
    for (const ly of levels) for (const z of [rz0, rz1 - 0.08]) bx(S, r0, ly, z, r1 + 0.08, ly + 0.1, z + 0.08, C.rackOrange, MT.enamel);
    for (const ly of levels) bx(S, r0 + 0.04, ly + 0.1, rz0 + 0.04, r1 + 0.04, ly + 0.115, rz1 - 0.04, [0.52, 0.46, 0.36, 1], MT.wood);
    const rnd = (i) => hash(i * 13.7 + 5);
    let id = 0;
    for (let li = 0; li < 3; li++) {
      const ly = levels[li] + 0.115;
      for (let x = r0 + 0.15; x < r1 - 0.3;) {
        const kind = rnd(id++), w = 0.3 + rnd(id++) * 0.35;
        if (x + w > r1 - 0.1) break;
        if (kind < 0.55) {
          const hh = 0.25 + rnd(id++) * 0.45, d = 0.45 + rnd(id++) * 0.3;
          bx(S, x, ly, rz0 + 0.1, x + w, ly + hh, rz0 + 0.1 + d, C.card.map((c, k) => k < 3 ? c * (0.8 + 0.35 * rnd(id)) : 1), MT.card);
          bx(S, x + w * 0.3, ly + hh * 0.98, rz0 + 0.1 + d, x + w * 0.7, ly + hh + 0.002, rz0 + 0.1 + d + 0.002, [0.75, 0.68, 0.5, 1], MT.card);
        } else if (kind < 0.8) {
          // a row of oil cans
          const cc = [[0.1, 0.32, 0.18, 1], [0.7, 0.08, 0.06, 1], [0.1, 0.22, 0.55, 1], [0.85, 0.65, 0.08, 1]][Math.floor(rnd(id++) * 4)];
          for (let k = 0; k < 4; k++) {
            cyl(S, [x + 0.08 + k * 0.15, ly + 0.15, rz1 - 0.25], 'y', 0.065, 0.3, 14, cc, MT.enamel);
            cyl(S, [x + 0.1 + k * 0.15, ly + 0.31, rz1 - 0.25], 'y', 0.02, 0.03, 8, C.black, MT.plastic);
          }
          x += 0.6 - w;
        } else {
          // plastic parts bins
          for (let k = 0; k < 3; k++) bx(S, x + k * 0.2, ly, rz0 + 0.2, x + k * 0.2 + 0.18, ly + 0.16, rz1 - 0.1, [0.12, 0.25, 0.55, 1], MT.gloss);
          x += 0.6 - w;
        }
        x += w + 0.08;
      }
    }
    for (let k = 0; k < 6; k++) tyre(S, [r0 + 0.5 + k * 0.78, levels[3] + 0.43, (rz0 + rz1) / 2], 'z', 0.32, 0.22, 20);
  }

  // the left wall: tyre rack, oil drums, the compressor, a hose reel, a wheel balancer
  function leftWall(G) {
    const S = G.solid, xw = ROOM.x0;
    // tyre rack: two rails per level, tyres standing in a row along the wall
    const z0 = -5.6, z1 = -1.6;
    for (const ly of [0.25, 1.25]) {
      for (const x of [xw + 0.12, xw + 0.55]) bx(S, x, ly, z0, x + 0.04, ly + 0.04, z1, C.darkSteel, MT.painted);
      for (let z = z0 + 0.2; z < z1 - 0.2; z += 0.24) tyre(S, [xw + 0.355, ly + 0.36, z], 'z', 0.33, 0.21, 20);
    }
    for (const z of [z0, z1 - 0.05]) for (const x of [xw + 0.1, xw + 0.57]) bx(S, x, 0, z, x + 0.05, 2.0, z + 0.05, C.darkSteel, MT.painted);
    // three 200-litre drums with their rolling hoops, on a spill pallet
    bx(S, xw + 0.15, 0, 0.4, xw + 1.05, 0.14, 2.9, [0.85, 0.65, 0.05, 1], MT.enamel);
    [[0.75, 0.15, 0.06], [0.12, 0.22, 0.5], [0.13, 0.3, 0.16]].forEach((c, i) => {
      const z = 0.85 + i * 0.68, col = [...c, 1];
      cyl(S, [xw + 0.6, 0.58, z], 'y', 0.29, 0.88, 22, col, MT.enamel, col.map((v, k) => k < 3 ? v * 0.8 : 1));
      for (const hy of [0.42, 0.73]) cyl(S, [xw + 0.6, 0.14 + hy, z], 'y', 0.3, 0.025, 22, col.map((v, k) => k < 3 ? v * 0.85 : 1), MT.enamel);
      cyl(S, [xw + 0.72, 1.03, z + 0.08], 'y', 0.03, 0.02, 10, C.steelGrey, MT.steel);
    });
    // the compressor: a horizontal tank on feet, motor, belt guard, gauge and a pressure line up the wall
    const cz = 4.6;
    cyl(S, [xw + 0.55, 0.42, cz], 'z', 0.26, 1.3, 22, C.enamelRed, MT.enamel);
    for (const dz of [-0.45, 0.45]) bx(S, xw + 0.35, 0, cz + dz - 0.04, xw + 0.75, 0.2, cz + dz + 0.04, C.darkSteel, MT.painted);
    cyl(S, [xw + 0.5, 0.82, cz + 0.25], 'z', 0.12, 0.32, 16, [0.15, 0.16, 0.17, 1], MT.painted);
    bx(S, xw + 0.48, 0.68, cz - 0.4, xw + 0.7, 0.96, cz - 0.02, C.darkSteel, MT.painted);
    cyl(S, [xw + 0.6, 1.0, cz - 0.2], 'x', 0.04, 0.04, 14, C.white, MT.glass);
    cyl(S, [xw + 0.1, 1.6, cz - 0.5], 'y', 0.015, 2.0, 8, C.chrome, MT.chrome);
    // hose reel on the wall
    cyl(S, [xw + 0.12, 1.6, 2.9], 'x', 0.22, 0.14, 22, C.yellow, MT.enamel, [0.15, 0.15, 0.16, 1]);
    cyl(S, [xw + 0.12, 1.6, 2.9], 'x', 0.16, 0.16, 18, [0.75, 0.1, 0.06, 1], MT.rubber);
    // wheel balancer in the corner
    bx(S, xw + 0.4, 0, -7.4, xw + 1.2, 0.85, -6.6, [0.55, 0.57, 0.6, 1], MT.painted);
    bx(S, xw + 0.38, 0.85, -7.42, xw + 1.22, 0.9, -6.58, C.black, MT.rubber);
    cyl(S, [xw + 1.45, 0.95, -7.0], 'x', 0.025, 0.5, 10, C.chrome, MT.chrome);
    bx(S, xw + 1.25, 0.95, -7.3, xw + 1.75, 1.3, -6.7, [0.55, 0.57, 0.6, 1], MT.painted);
    bx(S, xw + 0.5, 0.9, -7.35, xw + 1.0, 1.35, -7.3, C.black, MT.gloss);
  }

  // the right wall: a two-post lift, an engine on a stand, the fire point, the electrical board
  function rightWall(G) {
    const S = G.solid, xw = ROOM.x1;
    // the lift's bay: columns, base plates, an overhead beam, folded arms, the power unit
    const lx = 6.6, lz = -3.4;
    for (const sx of [-1.75, 1.75]) {
      const x = lx + sx;
      bx(S, x - 0.17, 0, lz - 0.2, x + 0.17, 0.02, lz + 0.2, C.darkSteel, MT.steel);
      bx(S, x - 0.13, 0.02, lz - 0.16, x + 0.13, 3.85, lz + 0.16, C.liftBlue, MT.enamel);
      bx(S, x - 0.06, 0.3, lz + 0.16, x + 0.06, 3.6, lz + 0.18, [0.6, 0.62, 0.64, 1], MT.steel);
      hazard(S, x - 0.135, lz - 0.165, x + 0.135, lz + 0.165, 0.02, 0.62);
      // the carriage and two arms folded along the bay
      bx(S, x - 0.16, 0.12, lz - 0.2, x + 0.16, 0.42, lz + 0.2, [0.3, 0.32, 0.34, 1], MT.painted);
      for (const dz of [-1, 1]) {
        const ax = x - Math.sign(sx) * 0.15;
        bx(S, Math.min(ax, ax - Math.sign(sx) * 0.12), 0.14, lz + dz * 0.12, Math.max(ax, ax - Math.sign(sx) * 0.12), 0.24, lz + dz * 1.2, [0.85, 0.66, 0.06, 1], MT.enamel);
        cyl(S, [ax - Math.sign(sx) * 0.06, 0.28, lz + dz * 1.15], 'y', 0.07, 0.08, 14, C.black, MT.rubber);
      }
    }
    bx(S, lx - 1.95, 3.85, lz - 0.12, lx + 1.95, 4.0, lz + 0.12, C.liftBlue, MT.enamel);
    bx(S, lx + 1.9, 1.0, lz - 0.45, lx + 2.15, 1.5, lz - 0.17, C.darkSteel, MT.painted);
    cyl(S, [lx + 2.02, 1.65, lz - 0.31], 'y', 0.1, 0.3, 14, [0.12, 0.12, 0.13, 1], MT.painted);
    // an engine block on a stand
    const ex = 7.4, ez = 2.4;
    bx(S, ex - 0.5, 0, ez - 0.05, ex + 0.5, 0.06, ez + 0.05, C.enamelRed, MT.enamel);
    bx(S, ex - 0.05, 0, ez - 0.45, ex + 0.05, 0.06, ez + 0.45, C.enamelRed, MT.enamel);
    bx(S, ex - 0.05, 0.06, ez - 0.05, ex + 0.05, 0.75, ez + 0.05, C.enamelRed, MT.enamel);
    bx(S, ex - 0.3, 0.6, ez - 0.25, ex + 0.25, 1.05, ez + 0.25, [0.38, 0.39, 0.41, 1], MT.steel);
    for (const sx of [-1, 1]) bx(S, ex - 0.25, 1.05, ez + sx * 0.12 - 0.1, ex + 0.2, 1.15, ez + sx * 0.12 + 0.1, [0.15, 0.16, 0.17, 1], MT.painted);
    cyl(S, [ex - 0.34, 0.82, ez], 'x', 0.12, 0.05, 16, C.darkSteel, MT.steel);
    for (const sx of [-1, 1]) for (let k = 0; k < 4; k++) cyl(S, [ex - 0.2 + k * 0.12, 0.9, ez + sx * 0.27], 'z', 0.03, 0.05, 8, C.darkSteel, MT.steel);
    for (const x of [ex - 0.45, ex + 0.45]) for (const z of [ez - 0.4, ez + 0.4]) cyl(S, [x, 0.04, z], 'x', 0.04, 0.03, 10, C.black, MT.rubber);
    // fire point: extinguisher on a bracket under a red sign
    bx(S, xw - 0.02, 1.6, 4.3, xw, 1.9, 4.6, [0.75, 0.06, 0.05, 1], MT.card);
    cyl(S, [xw - 0.14, 0.75, 4.45], 'y', 0.08, 0.55, 16, [0.78, 0.06, 0.05, 1], MT.enamel);
    cyl(S, [xw - 0.14, 1.07, 4.45], 'y', 0.025, 0.09, 8, C.black, MT.plastic);
    bx(S, xw - 0.06, 0.6, 4.4, xw, 0.66, 4.5, C.darkSteel, MT.steel);
    // electrical board with its conduit going up
    bx(S, xw - 0.18, 1.4, 6.6, xw, 2.3, 7.4, [0.6, 0.61, 0.6, 1], MT.painted);
    bx(S, xw - 0.19, 1.85, 6.62, xw - 0.18, 1.9, 6.7, C.black, MT.plastic);
    cyl(S, [xw - 0.09, 3.45, 7.0], 'y', 0.03, 2.3, 8, [0.55, 0.56, 0.58, 1], MT.steel);
    // a waste-oil drainer on wheels
    cyl(S, [8.2, 0.55, 5.6], 'y', 0.22, 0.8, 18, [0.9, 0.55, 0.05, 1], MT.enamel);
    cyl(S, [8.2, 1.05, 5.6], 'y', 0.3, 0.06, 18, C.black, MT.plastic);
    cyl(S, [8.2, 1.5, 5.6], 'y', 0.02, 0.9, 8, C.chrome, MT.chrome);
  }

  // things on the floor: a trolley jack, a creeper, axle stands, an oil pan, a rolling stool
  function floorKit(G) {
    const S = G.solid;
    // trolley jack, its long handle resting on the floor
    const jx = -3.3, jz = 2.6;
    bx(S, jx - 0.15, 0.04, jz - 0.35, jx + 0.15, 0.18, jz + 0.35, C.enamelRed, MT.enamel);
    for (const sx of [-1, 1]) for (const dz of [-0.3, 0.3]) cyl(S, [jx + sx * 0.17, 0.05, jz + dz], 'x', 0.05, 0.04, 12, C.black, MT.rubber);
    cyl(S, [jx, 0.22, jz + 0.38], 'y', 0.06, 0.04, 14, C.darkSteel, MT.steel);
    obox(S, [jx, 0.3, jz - 0.85], [1, 0, 0], norm([0, 0.3, -1]), norm([0, 0.96, 0.29]), [0.02, 0.6, 0.02], C.enamelRed);
    // a mechanic's creeper
    const cx = 2.6, cz = 1.6;
    bx(S, cx - 0.25, 0.1, cz - 0.5, cx + 0.25, 0.14, cz + 0.5, [0.15, 0.15, 0.16, 1], MT.gloss);
    bx(S, cx - 0.2, 0.14, cz + 0.28, cx + 0.2, 0.2, cz + 0.45, [0.15, 0.15, 0.16, 1], MT.gloss);
    for (const sx of [-1, 1]) for (const dz of [-0.4, 0, 0.4]) cyl(S, [cx + sx * 0.2, 0.04, cz + dz], 'x', 0.04, 0.03, 10, C.black, MT.rubber);
    // axle stands by the lift
    for (const z of [-5.0, -4.5]) {
      const x = 4.3;
      cyl(S, [x, 0.25, z], 'y', 0.035, 0.5, 10, C.enamelRed, MT.enamel);
      bx(S, x - 0.13, 0, z - 0.13, x + 0.13, 0.03, z + 0.13, C.enamelRed, MT.enamel);
      cyl(S, [x, 0.52, z], 'y', 0.05, 0.04, 10, C.darkSteel, MT.steel);
    }
    // an oil drain pan by the rear of the car
    cyl(S, [1.3, 0.04, -3.8], 'y', 0.3, 0.08, 22, C.black, MT.gloss);
    cyl(S, [1.3, 0.081, -3.8], 'y', 0.26, 0.002, 22, [0.03, 0.025, 0.02, 1], [0.08, 0, 0, 1]);
    // a rolling stool
    cyl(S, [-2.6, 0.48, -3.2], 'y', 0.2, 0.08, 18, C.black, MT.fabric);
    cyl(S, [-2.6, 0.26, -3.2], 'y', 0.025, 0.36, 8, C.chrome, MT.chrome);
    for (let k = 0; k < 5; k++) { const a = k / 5 * Math.PI * 2; obox(S, [-2.6 + Math.cos(a) * 0.12, 0.07, -3.2 + Math.sin(a) * 0.12], norm([Math.cos(a), 0, Math.sin(a)]), [0, 1, 0], norm([-Math.sin(a), 0, Math.cos(a)]), [0.12, 0.015, 0.015], C.darkSteel); cyl(S, [-2.6 + Math.cos(a) * 0.23, 0.03, -3.2 + Math.sin(a) * 0.23], 'y', 0.025, 0.05, 8, C.black, MT.rubber); }
    // spare wheels leaning by the door, a broom
    for (let k = 0; k < 3; k++) tyre(S, [-6.5 + k * 0.05, 0.11 + k * 0.22, 8.3], 'y', 0.33, 0.21, 20);
    obox(S, [-4.6, 0.75, 8.85], norm([0.35, 0.94, 0]), norm([0.94, -0.35, 0]), [0, 0, 1], [0.012, 0.75, 0.012], C.wood);
    bx(S, -4.42, 0, 8.7, -3.98, 0.1, 8.95, C.black, MT.plastic);
  }

  function build() {
    G = { floor: new Batch(true), solid: new Batch(true), wall: new Batch(true), glow: new Batch(true) };
    room(G); backWall(G); leftWall(G); rightWall(G); floorKit(G);
  }
  return {
    ROOM, LP, LC, count: LIGHTS.length,
    draw() { if (!G) build(); G.floor.draw(3); G.wall.draw(5); G.solid.draw(4); G.glow.draw(2); },
    stats() { return G ? G.solid.n + G.wall.n + G.floor.n + G.glow.n : 0; },
  };
})();
