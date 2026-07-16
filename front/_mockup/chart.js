/* m-chart — self-contained, theme-aware interactive SVG charts for Metriquee.
   No external dependencies. Renders in pixel coordinates (crisp text, no distortion),
   measures its own width via ResizeObserver, and draws a crosshair + HTML tooltip on hover.

   Usage (web component):
     <m-chart kind="area" height="200" theme="dark" line="#8b5cf6"
              data='{"x":[...labels],"y":[...nums]}'></m-chart>

   Supported `kind`:
     sparkline  -> tiny area, no axes/tooltip            data {y:[...], x?:[...]}
     area       -> single area+line, axes, tooltip       data {x:[...],y:[...], unit?, fmt?}
     line       -> single line, axes, tooltip            data {x:[...],y:[...]}
     multiline  -> N lines, legend, tooltip              data {x:[...], series:[{name,color,y:[]}], unit?}
     bar        -> vertical bars                          data {labels:[...], values:[...], colors?:[...]}
     hbar       -> horizontal bars (used for distributions)
*/
(function () {
  const NS = 'http://www.w3.org/2000/svg';
  function el(tag, attrs) {
    const n = document.createElementNS(NS, tag);
    if (attrs) for (const k in attrs) n.setAttribute(k, attrs[k]);
    return n;
  }
  function themeColors(theme) {
    if (theme === 'light') {
      return { grid: '#e7ecf2', axis: '#7a8a99', text: '#51606f', surface: '#ffffff', crosshair: '#94a3b8' };
    }
    return { grid: '#1b2230', axis: '#52617a', text: '#8a9bb0', surface: '#11161d', crosshair: '#4a5568' };
  }
  function niceNum(v) {
    if (v >= 1000000) return (v / 1000000).toFixed(v % 1000000 === 0 ? 0 : 1) + 'M';
    if (v >= 1000) return (v / 1000).toFixed(v % 1000 === 0 ? 0 : 1) + 'k';
    if (v >= 100) return Math.round(v).toString();
    if (v >= 10) return v.toFixed(0);
    if (v >= 1) return v.toFixed(1);
    return v.toFixed(2);
  }

  class MChart extends HTMLElement {
    static get observedAttributes() { return ['data', 'kind', 'height', 'line', 'theme', 'unit', 'smooth']; }
    connectedCallback() {
      this.style.display = 'block';
      this.style.position = 'relative';
      this.style.width = '100%';
      this._wrap = document.createElement('div');
      this._wrap.style.position = 'relative';
      this._wrap.style.width = '100%';
      this._tip = document.createElement('div');
      Object.assign(this._tip.style, {
        position: 'absolute', pointerEvents: 'none', opacity: '0', transition: 'opacity .08s',
        font: '11px/1.4 "IBM Plex Mono", ui-monospace, monospace', padding: '6px 8px',
        borderRadius: '6px', whiteSpace: 'nowrap', zIndex: '5', transform: 'translate(-50%,-115%)',
        boxShadow: '0 6px 20px rgba(0,0,0,.35)'
      });
      this._wrap.appendChild(this._tip);
      this.appendChild(this._wrap);
      this._ro = new ResizeObserver(() => this._render());
      this._ro.observe(this);
      this._render();
    }
    disconnectedCallback() { this._ro && this._ro.disconnect(); }
    attributeChangedCallback() { if (this.isConnected) this._render(); }

    _data() {
      try { return JSON.parse(this.getAttribute('data') || '{}'); } catch (e) { return {}; }
    }
    _render() {
      if (!this._wrap) return;
      const W = this.clientWidth || 600;
      const H = parseInt(this.getAttribute('height') || '180', 10);
      const kind = this.getAttribute('kind') || 'area';
      const theme = this.getAttribute('theme') || 'dark';
      const accent = this.getAttribute('line') || '#8b5cf6';
      const unit = this.getAttribute('unit') || '';
      const smooth = this.getAttribute('smooth') !== 'false';
      const c = themeColors(theme);
      const data = this._data();
      // clear previous svg
      const old = this._wrap.querySelector('svg'); if (old) old.remove();
      const svg = el('svg', { width: W, height: H, viewBox: `0 0 ${W} ${H}` });
      svg.style.display = 'block';
      svg.style.overflow = 'visible';
      this._wrap.style.height = H + 'px';

      if (kind === 'sparkline') { this._sparkline(svg, W, H, data, accent); }
      else if (kind === 'bar') { this._bar(svg, W, H, data, c, accent, theme); }
      else if (kind === 'hbar') { this._hbar(svg, W, H, data, c); }
      else { this._series(svg, W, H, data, c, accent, kind, unit, smooth, theme); }

      this._wrap.insertBefore(svg, this._tip);
    }

    _path(pts, smooth) {
      if (!pts.length) return '';
      if (!smooth || pts.length < 3) return 'M' + pts.map(p => p[0] + ',' + p[1]).join(' L');
      let d = 'M' + pts[0][0] + ',' + pts[0][1];
      for (let i = 0; i < pts.length - 1; i++) {
        const p0 = pts[i === 0 ? 0 : i - 1], p1 = pts[i], p2 = pts[i + 1], p3 = pts[i + 2] || p2;
        const t = 0.18;
        const c1x = p1[0] + (p2[0] - p0[0]) * t, c1y = p1[1] + (p2[1] - p0[1]) * t;
        const c2x = p2[0] - (p3[0] - p1[0]) * t, c2y = p2[1] - (p3[1] - p1[1]) * t;
        d += ` C${c1x},${c1y} ${c2x},${c2y} ${p2[0]},${p2[1]}`;
      }
      return d;
    }

    _sparkline(svg, W, H, data, accent) {
      const y = data.y || [];
      if (!y.length) return;
      const min = Math.min(...y), max = Math.max(...y), rng = (max - min) || 1;
      const pad = 2;
      const pts = y.map((v, i) => [pad + (i / (y.length - 1)) * (W - pad * 2), H - pad - ((v - min) / rng) * (H - pad * 2)]);
      const gid = 'sg' + Math.random().toString(36).slice(2, 7);
      const grad = el('linearGradient', { id: gid, x1: 0, y1: 0, x2: 0, y2: 1 });
      grad.appendChild(el('stop', { offset: '0%', 'stop-color': accent, 'stop-opacity': '0.30' }));
      grad.appendChild(el('stop', { offset: '100%', 'stop-color': accent, 'stop-opacity': '0' }));
      const defs = el('defs'); defs.appendChild(grad); svg.appendChild(defs);
      const line = this._path(pts, true);
      svg.appendChild(el('path', { d: line + ` L${pts[pts.length - 1][0]},${H} L${pts[0][0]},${H} Z`, fill: `url(#${gid})`, stroke: 'none' }));
      svg.appendChild(el('path', { d: line, fill: 'none', stroke: accent, 'stroke-width': '1.6', 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }));
      const last = pts[pts.length - 1];
      svg.appendChild(el('circle', { cx: last[0], cy: last[1], r: '2.2', fill: accent }));
    }

    _series(svg, W, H, data, c, accent, kind, unit, smooth, theme) {
      const x = data.x || [];
      let series = data.series;
      if (!series) series = [{ name: data.name || '', color: accent, y: data.y || [] }];
      const n = (series[0] && series[0].y.length) || 0;
      if (!n) return;
      const mL = 44, mR = 10, mT = 12, mB = 22;
      const pw = W - mL - mR, ph = H - mT - mB;
      let max = -Infinity, min = Infinity;
      series.forEach(s => s.y.forEach(v => { if (v > max) max = v; if (v < min) min = v; }));
      if (data.min0 !== false) min = Math.min(min, 0);
      if (min === max) max = min + 1;
      // round max up a touch
      const ticks = 4;
      const X = i => mL + (i / (n - 1)) * pw;
      const Y = v => mT + ph - ((v - min) / (max - min)) * ph;
      // grid + y labels
      for (let t = 0; t <= ticks; t++) {
        const val = min + (t / ticks) * (max - min);
        const yy = Y(val);
        svg.appendChild(el('line', { x1: mL, y1: yy, x2: W - mR, y2: yy, stroke: c.grid, 'stroke-width': '1' }));
        const tx = document.createElementNS(NS, 'text');
        tx.setAttribute('x', mL - 7); tx.setAttribute('y', yy + 3); tx.setAttribute('text-anchor', 'end');
        tx.setAttribute('fill', c.axis); tx.setAttribute('font-size', '10'); tx.setAttribute('font-family', '"IBM Plex Mono", monospace');
        tx.textContent = niceNum(val) + (unit && t === ticks ? unit : '');
        svg.appendChild(tx);
      }
      // x labels (first, mid, last)
      [0, Math.floor((n - 1) / 2), n - 1].forEach((i, k) => {
        if (!x[i]) return;
        const tx = document.createElementNS(NS, 'text');
        const xx = X(i);
        tx.setAttribute('x', k === 0 ? mL : k === 2 ? W - mR : xx);
        tx.setAttribute('y', H - 6); tx.setAttribute('text-anchor', k === 0 ? 'start' : k === 2 ? 'end' : 'middle');
        tx.setAttribute('fill', c.axis); tx.setAttribute('font-size', '10'); tx.setAttribute('font-family', '"IBM Plex Mono", monospace');
        tx.textContent = x[i];
        svg.appendChild(tx);
      });
      // area fill for single area
      if (kind === 'area' && series.length === 1) {
        const pts = series[0].y.map((v, i) => [X(i), Y(v)]);
        const gid = 'ag' + Math.random().toString(36).slice(2, 7);
        const grad = el('linearGradient', { id: gid, x1: 0, y1: 0, x2: 0, y2: 1 });
        grad.appendChild(el('stop', { offset: '0%', 'stop-color': accent, 'stop-opacity': '0.28' }));
        grad.appendChild(el('stop', { offset: '100%', 'stop-color': accent, 'stop-opacity': '0' }));
        const defs = el('defs'); defs.appendChild(grad); svg.appendChild(defs);
        const lp = this._path(pts, smooth);
        svg.appendChild(el('path', { d: lp + ` L${X(n - 1)},${mT + ph} L${X(0)},${mT + ph} Z`, fill: `url(#${gid})`, stroke: 'none' }));
      }
      // lines
      series.forEach(s => {
        const pts = s.y.map((v, i) => [X(i), Y(v)]);
        svg.appendChild(el('path', { d: this._path(pts, smooth), fill: 'none', stroke: s.color || accent, 'stroke-width': '1.8', 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }));
      });
      // hover layer
      const cross = el('line', { x1: 0, y1: mT, x2: 0, y2: mT + ph, stroke: c.crosshair, 'stroke-width': '1', 'stroke-dasharray': '3 3', opacity: '0' });
      svg.appendChild(cross);
      const dots = series.map(s => { const d = el('circle', { r: '3.2', fill: c.surface, stroke: s.color || accent, 'stroke-width': '2', opacity: '0' }); svg.appendChild(d); return d; });
      const hit = el('rect', { x: mL, y: mT, width: pw, height: ph, fill: 'transparent' });
      svg.appendChild(hit);
      const tip = this._tip;
      const self = this;
      hit.addEventListener('mousemove', ev => {
        const r = svg.getBoundingClientRect();
        const px = ev.clientX - r.left;
        let i = Math.round(((px - mL) / pw) * (n - 1));
        i = Math.max(0, Math.min(n - 1, i));
        cross.setAttribute('x1', X(i)); cross.setAttribute('x2', X(i)); cross.setAttribute('opacity', '1');
        dots.forEach((d, k) => { d.setAttribute('cx', X(i)); d.setAttribute('cy', Y(series[k].y[i])); d.setAttribute('opacity', '1'); });
        const rows = series.map(s => `<span style="display:inline-block;width:7px;height:7px;border-radius:2px;background:${s.color || accent};margin-right:5px"></span>${s.name ? s.name + ' ' : ''}<b style="font-weight:600">${niceNum(s.y[i])}${unit}</b>`).join('<br>');
        tip.innerHTML = `<div style="color:${c.axis};margin-bottom:3px">${x[i] || ''}</div>${rows}`;
        tip.style.background = theme === 'light' ? '#0d1117' : '#0b0f14';
        tip.style.color = '#e6edf3';
        tip.style.border = '1px solid ' + (theme === 'light' ? '#0d1117' : '#2e3a4b');
        tip.style.left = X(i) + 'px';
        tip.style.top = Y(Math.max(...series.map(s => s.y[i]))) + 'px';
        tip.style.opacity = '1';
      });
      hit.addEventListener('mouseleave', () => {
        cross.setAttribute('opacity', '0'); dots.forEach(d => d.setAttribute('opacity', '0')); tip.style.opacity = '0';
      });
    }

    _bar(svg, W, H, data, c, accent, theme) {
      const labels = data.labels || [], values = data.values || [], colors = data.colors || [];
      if (!values.length) return;
      const mL = 40, mR = 8, mT = 10, mB = 22;
      const pw = W - mL - mR, ph = H - mT - mB;
      const max = Math.max(...values) || 1;
      const ticks = 3;
      for (let t = 0; t <= ticks; t++) {
        const val = (t / ticks) * max, yy = mT + ph - (t / ticks) * ph;
        svg.appendChild(el('line', { x1: mL, y1: yy, x2: W - mR, y2: yy, stroke: c.grid }));
        const tx = document.createElementNS(NS, 'text');
        tx.setAttribute('x', mL - 6); tx.setAttribute('y', yy + 3); tx.setAttribute('text-anchor', 'end');
        tx.setAttribute('fill', c.axis); tx.setAttribute('font-size', '10'); tx.setAttribute('font-family', '"IBM Plex Mono", monospace');
        tx.textContent = niceNum(val); svg.appendChild(tx);
      }
      const gap = 0.32, bw = (pw / values.length) * (1 - gap);
      values.forEach((v, i) => {
        const x = mL + (pw / values.length) * (i + gap / 2), h = (v / max) * ph, y = mT + ph - h;
        const rect = el('rect', { x: x, y: y, width: bw, height: Math.max(1, h), rx: '2', fill: colors[i] || accent });
        rect.style.cursor = 'pointer';
        rect.addEventListener('mouseenter', () => { rect.setAttribute('opacity', '0.8'); this._tip.innerHTML = `${labels[i] || ''} <b>${niceNum(v)}</b>`; this._tip.style.background = theme === 'light' ? '#0d1117' : '#0b0f14'; this._tip.style.color = '#e6edf3'; this._tip.style.border = 'none'; this._tip.style.left = (x + bw / 2) + 'px'; this._tip.style.top = y + 'px'; this._tip.style.opacity = '1'; });
        rect.addEventListener('mouseleave', () => { rect.setAttribute('opacity', '1'); this._tip.style.opacity = '0'; });
        svg.appendChild(rect);
        const tx = document.createElementNS(NS, 'text');
        tx.setAttribute('x', x + bw / 2); tx.setAttribute('y', H - 7); tx.setAttribute('text-anchor', 'middle');
        tx.setAttribute('fill', c.axis); tx.setAttribute('font-size', '10'); tx.setAttribute('font-family', '"IBM Plex Mono", monospace');
        tx.textContent = labels[i] || ''; svg.appendChild(tx);
      });
    }

    _hbar(svg, W, H, data, c) {
      const rows = data.rows || []; // [{label,value,color}]
      if (!rows.length) return;
      const max = Math.max(...rows.map(r => r.value)) || 1;
      const rh = H / rows.length, bh = Math.min(14, rh * 0.5), labelW = 0;
      rows.forEach((r, i) => {
        const y = i * rh + (rh - bh) / 2;
        const w = (r.value / max) * (W - 4);
        svg.appendChild(el('rect', { x: 0, y: y, width: w, height: bh, rx: '3', fill: r.color || '#8b5cf6' }));
      });
    }
  }
  if (!customElements.get('m-chart')) customElements.define('m-chart', MChart);
  window.MChart = MChart;
})();
