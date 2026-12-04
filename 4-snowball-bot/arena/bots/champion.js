// "Ice Ferret": accuracy-first focus fire, exact dodging of incoming balls, cover and spacing.
registerBot({
  name: 'Ice Ferret',
  plan: 'Shoot only sure hits, focus the weakest, dodge exact ball paths, use walls as cover.',
  think(s, mem) {
    const R = s.rules;
    const W = s.field.w, H = s.field.h;
    const UR = R.unitRadius, BR = R.ballRadius, BIG_R = R.bigBallRadius;
    const SPEED = R.speed, TICK = R.tick;
    const HALF = R.spreadDeg * Math.PI / 180;
    const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
    const dist = (ax, ay, bx, by) => Math.hypot(ax - bx, ay - by);

    // ---- enemy velocity estimate (smoothed) ----
    mem.pos = mem.pos || {};
    mem.vel = mem.vel || {};
    const vel = {};
    for (const e of s.enemies) {
      const p = mem.pos[e.id];
      const inst = p ? { x: (e.x - p.x) / TICK, y: (e.y - p.y) / TICK } : { x: 0, y: 0 };
      const old = mem.vel[e.id] || { x: 0, y: 0 };
      vel[e.id] = { x: 0.5 * old.x + 0.5 * inst.x, y: 0.5 * old.y + 0.5 * inst.y };
    }
    mem.pos = {}; mem.vel = {};
    for (const e of s.enemies) { mem.pos[e.id] = { x: e.x, y: e.y }; mem.vel[e.id] = vel[e.id]; }

    const E = s.enemies.filter(e => e.alive);
    const ours = s.me.filter(u => u.alive);
    if (!E.length || !ours.length) return s.me.map(() => ({}));

    // ---- geometry helpers ----
    function segRect(ax, ay, bx, by, rx, ry, rw, rh) {
      let t0 = 0, t1 = 1;
      const dx = bx - ax, dy = by - ay;
      const p = [-dx, dx, -dy, dy], q = [ax - rx, rx + rw - ax, ay - ry, ry + rh - ay];
      for (let i = 0; i < 4; i++) {
        if (p[i] === 0) { if (q[i] < 0) return false; continue; }
        const r = q[i] / p[i];
        if (p[i] < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
        else { if (r < t0) return false; if (r < t1) t1 = r; }
      }
      return true;
    }
    const wallBlocks = (ax, ay, bx, by, pad) =>
      s.walls.some(w => segRect(ax, ay, bx, by, w.x - pad, w.y - pad, w.w + 2 * pad, w.h + 2 * pad));
    function distToSeg(px, py, ax, ay, bx, by) {
      const dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy || 1;
      const k = clamp(((px - ax) * dx + (py - ay) * dy) / l2, 0, 1);
      return Math.hypot(ax + dx * k - px, ay + dy * k - py);
    }

    // ---- shot evaluation: lead the target, estimate hit chance from the +-4 degree error ----
    function shotFor(u, e, dmg) {
      const sp = dmg > 1 ? R.bigBallSpeed : R.ballSpeed;
      const v = vel[e.id] || { x: 0, y: 0 };
      let px = e.x, py = e.y, tt = dist(u.x, u.y, e.x, e.y) / sp;
      for (let i = 0; i < 3; i++) {
        px = clamp(e.x + v.x * tt, 0, W); py = clamp(e.y + v.y * tt, 0, H);
        tt = dist(u.x, u.y, px, py) / sp;
      }
      const d = dist(u.x, u.y, px, py);
      if (d > R.range - 15) return null;
      const rHit = (dmg > 1 ? BIG_R : BR) + UR;
      const P = d <= rHit ? 1 : Math.min(1, Math.asin(rHit / d) / HALF);
      if (wallBlocks(u.x, u.y, px, py, dmg > 1 ? BIG_R : BR)) return null;
      for (const f of ours) {
        if (f === u || !f.alive) continue;
        if (distToSeg(f.x, f.y, u.x, u.y, px, py) < UR + BR + 4) return null;
      }
      return { px, py, d, P };
    }

    // global focus: weakest, then closest to our group
    const cx = ours.reduce((a, u) => a + u.x, 0) / ours.length;
    const cy = ours.reduce((a, u) => a + u.y, 0) / ours.length;
    let focus = E[0], fs = Infinity;
    for (const e of E) {
      const sc = e.hp * 250 + dist(e.x, e.y, cx, cy);
      if (sc < fs) { fs = sc; focus = e; }
    }

    // gift: the closest snowman goes, if clearly closer than every enemy
    let giftRunner = -1;
    if (s.gift) {
      let best = Infinity;
      for (const u of ours) {
        const d = dist(u.x, u.y, s.gift.x, s.gift.y);
        if (d < best) { best = d; giftRunner = u.id; }
      }
      const eb = Math.min(...E.map(e => dist(e.x, e.y, s.gift.x, s.gift.y)));
      if (best > eb * 0.9) giftRunner = -1;
    }

    const DIRS = [null, [1, 0], [-1, 0], [0, 1], [0, -1], [0.7071, 0.7071], [-0.7071, 0.7071], [0.7071, -0.7071], [-0.7071, -0.7071]];

    return s.me.map(u => {
      if (!u.alive) return {};
      const cmd = {};
      const dmgNow = u.big ? 2 : 1;

      // 1. target to fight: weakest enemy in reach, else focus
      let tgt = null, tScore = Infinity;
      for (const e of E) {
        const sc = e.hp * 250 + dist(u.x, u.y, e.x, e.y) + (e === focus ? -80 : 0);
        if (sc < tScore) { tScore = sc; tgt = e; }
      }

      // 2. shoot the best sure shot
      if (u.reload <= 0) {
        let best = null, bv = -Infinity;
        for (const e of E) {
          const sh = shotFor(u, e, dmgNow);
          if (!sh || sh.P < 0.45) continue;
          const kill = e.hp <= dmgNow ? 0.6 : 0;
          const v = sh.P * (1 + kill) + (e === focus ? 0.15 : 0) - sh.d / 3000;
          if (v > bv) { bv = v; best = { e, sh }; }
        }
        if (best) cmd.throw = [best.sh.px, best.sh.py];
      }

      // 3. movement: dodge > gift > stay in the sweet spot (200-330 px), exposed as little as possible
      const threatCost = (x, y, mx, my) => {
        let c = 0;
        for (const b of s.balls) {
          const dmg = b.big ? 2 : 1, rr = UR + (b.big ? BIG_R : BR) + 3;
          let bx0 = b.x, by0 = b.y;
          for (let k = 1; k <= 20; k++) {
            const t = k * 0.05;
            const bx = b.x + b.vx * t, by = b.y + b.vy * t;
            if (wallBlocks(b.x, b.y, bx, by, BR)) break;
            if (bx < -30 || bx > W + 30 || by < -30 || by > H + 30) break;
            const px = clamp(x + mx * SPEED * t, UR, W - UR), py = clamp(y + my * SPEED * t, UR, H - UR);
            if (dist(px, py, bx, by) < rr) { c += 60 * dmg * (1.1 - t * 0.5); break; }
          }
        }
        return c;
      };

      // blizzard: safe band |x - 600| <= half; it shrinks ~21 px/s after 30 s down to 140 px at 52 s
      const zh = (s.zone.x1 - s.zone.x0) / 2;
      const hNext = s.t >= R.stormStart ? Math.max(R.stormMinHalf || 140, zh - 21) : zh;

      let bestMove = null, bestCost = Infinity;
      for (const d of DIRS) {
        const mx = d ? d[0] : 0, my = d ? d[1] : 0;
        const x1 = clamp(u.x + mx * SPEED * 0.5, UR, W - UR), y1 = clamp(u.y + my * SPEED * 0.5, UR, H - UR);
        let c = threatCost(u.x, u.y, mx, my);
        const off = Math.abs(x1 - W / 2) - (hNext - 12);
        if (off > 0) c += 30 + off * 3;
        if (giftRunner === u.id && s.gift) {
          c += dist(x1, y1, s.gift.x, s.gift.y) * 0.3;
        } else {
          if (tgt) {
            const dt = dist(x1, y1, tgt.x, tgt.y);
            if (dt > 340) c += (dt - 340) * 0.8;
            if (dt < 200) c += (200 - dt) * 0.4;
          }
          for (const e of E) {
            if (dist(x1, y1, e.x, e.y) < R.range && !wallBlocks(e.x, e.y, x1, y1, 2)) c += 1.5;
          }
          const sh = tgt ? shotFor({ x: x1, y: y1, big: u.big, id: u.id }, tgt, dmgNow) : null;
          if (sh) c -= 5 * sh.P;
        }
        if (wallBlocks(u.x, u.y, x1, y1, UR * 0.5)) c += 3;
        for (const f of ours) {
          if (f === u || !f.alive) continue;
          const dd = dist(x1, y1, f.x, f.y);
          if (dd < 60) c += (60 - dd) * 0.8;
        }
        if (c < bestCost - 1e-9) { bestCost = c; bestMove = d; }
      }
      if (bestMove) cmd.move = [bestMove[0], bestMove[1]];
      else cmd.move = [0, 0];
      return cmd;
    });
  }
});
