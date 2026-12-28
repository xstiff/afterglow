// Dashboard card for Afterglow: a live preview of the strip, its status, and the modes.
// leds.mjs is a copy of panel/leds.mjs; panel/test.mjs checks that they are the same.
import { DEFAULTS, LAYOUT, ledPositions, toScreen } from './leds.mjs';

const STYLE = `
  ha-card { overflow: hidden; }
  canvas { display: block; width: 100%; background: #050506; cursor: pointer; }
  .body { padding: 12px 16px 16px; display: grid; gap: 12px; }
  .status { display: flex; align-items: center; gap: 8px; color: var(--primary-text-color); }
  .power { margin-left: auto; color: var(--secondary-text-color); font-variant-numeric: tabular-nums; }
  .status::before { content: ""; width: 8px; height: 8px; border-radius: 50%; background: var(--disabled-text-color, #888); }
  .status.on::before { background: #27a644; }
  .modes { display: flex; flex-wrap: wrap; gap: 8px; }
  button { flex: 1 1 auto; min-height: 40px; padding: 0 14px; font: 500 14px/1 inherit; font-family: inherit; color: var(--secondary-text-color);
    background: var(--secondary-background-color); border: 1px solid var(--divider-color); border-radius: 99px; cursor: pointer; }
  button:focus-visible { outline: 2px solid var(--primary-color); outline-offset: 2px; }
  button[aria-pressed=true] { color: var(--primary-text-color); border-color: #27a644; box-shadow: 0 0 0 1px #27a644, 0 0 14px rgb(39 166 68 / .5); }
  button:disabled { opacity: .5; cursor: default; }
  .light { border-radius: 12px; }
  [hidden] { display: none; }
`;
const element = (tag, props, ...children) => { const e = Object.assign(document.createElement(tag), props); e.append(...children); return e; };

class AfterglowCard extends HTMLElement {
  static getStubConfig(hass) {
    const entity = Object.values(hass.entities).find(e => e.platform === 'afterglow' && e.entity_id.startsWith('select.'));
    return { entity: entity?.entity_id ?? '' };
  }
  static getConfigForm() {
    return { schema: [{ name: 'entity', required: true, selector: { entity: { filter: { integration: 'afterglow', domain: 'select' } } } }] };
  }
  getCardSize() { return 5; }
  getGridOptions() { return { columns: 12, min_columns: 6 }; }

  setConfig(config) {
    if (!config.entity) throw Error('Choose the Afterglow mode entity');
    if (config.entity !== this.config?.entity) this.stop();
    this.config = config;
    if (!this.shadowRoot) this.build();
    this.start();
  }
  build() {
    this.canvas = element('canvas', { onclick: () => this.more(this.light) });
    this.canvas.setAttribute('role', 'img');
    this.status = element('div', { className: 'status' });
    this.status.setAttribute('role', 'status');
    this.modes = element('div', { className: 'modes' });
    this.modes.setAttribute('role', 'group');
    this.adjust = element('button', { className: 'light', onclick: () => this.more(this.light) });
    this.attachShadow({ mode: 'open' }).append(element('style', { textContent: STYLE }),
      element('ha-card', {}, this.canvas, element('div', { className: 'body' }, this.status, this.modes, this.adjust)));
  }
  set hass(hass) {
    const before = this._hass;
    this._hass = hass;
    if (!this.shadowRoot) return;
    if (before?.connection !== hass.connection) { this.stop(); }
    const { entity } = this.config, mode = hass.states[entity], device = hass.entities[entity]?.device_id;
    const mine = key => Object.values(hass.entities).find(e => e.device_id === device && e.platform === 'afterglow' && e.translation_key === key)?.entity_id;
    this.light = device && mine('light');
    const status = hass.states[device && mine('status')], power = hass.states[device && mine('power')], polish = hass.language?.startsWith('pl');
    const available = Boolean(mode) && mode.state !== 'unavailable';
    if (available && !this.wasAvailable) this.stop(); // connected again
    this.wasAvailable = available;
    this.canvas.setAttribute('aria-label', polish ? 'Podgląd świateł za telewizorem' : 'Preview of the lights behind the TV');
    this.status.textContent = available && status ? hass.formatEntityState(status) : polish ? 'Afterglow nie odpowiada' : 'Afterglow does not answer';
    if (available && power) this.status.append(' ', element('span', { className: 'power', textContent: hass.formatEntityState(power) }));
    this.status.classList.toggle('on', available && !['off', 'waiting'].includes(status?.state));
    const options = mode?.attributes.options ?? [];
    if (options.join() !== this.options) {
      this.options = options.join();
      this.modes.replaceChildren(...options.map(option => element('button', { value: option, onclick: () => this.choose(option) })));
    }
    for (const b of this.modes.children) {
      b.textContent = hass.formatEntityState(mode, b.value);
      b.disabled = !available;
      b.setAttribute('aria-pressed', b.value === (this.chosen ?? mode.state));
    }
    this.adjust.hidden = !available || mode.state !== 'light' || !this.light;
    this.adjust.textContent = polish ? 'Kolor, jasność i wzory' : 'Colour, brightness and patterns';
    this.start();
  }
  async choose(option) {
    this.chosen = option; // show it at once
    this.hass = this._hass;
    try { await this._hass.callService('select', 'select_option', { option }, { entity_id: this.config.entity }); } catch { /* Home Assistant shows the problem */ }
    this.chosen = undefined;
    this.hass = this._hass;
  }
  more(entityId) {
    if (entityId) this.dispatchEvent(new CustomEvent('hass-more-info', { bubbles: true, composed: true, detail: { entityId } }));
  }

  // The preview only runs while the card is on screen.
  connectedCallback() {
    this.seen = new IntersectionObserver(([e]) => { this.visible = e.isIntersecting; this.visible ? this.start() : this.stop(); });
    this.seen.observe(this);
    this.resized = new ResizeObserver(() => this.draw());
    this.resized.observe(this);
  }
  disconnectedCallback() {
    this.seen.disconnect();
    this.resized.disconnect();
    this.visible = false;
    this.stop();
  }
  start() {
    if (this.preview || !this.visible || !this._hass || !this.wasAvailable) return;
    const mine = this.preview = this._hass.connection.subscribeMessage(m => { if (this.preview === mine) this.receive(m); }, { type: 'afterglow/preview', entity_id: this.config.entity });
    mine.catch(() => { if (this.preview === mine) setTimeout(() => { if (this.preview === mine) { this.preview = undefined; this.start(); } }, 5000); });
  }
  stop() {
    const old = this.preview;
    this.preview = undefined;
    old?.then(end => end()).catch(() => {});
  }
  receive({ layout, leds }) {
    if (layout) this.places = ledPositions({ ...DEFAULTS, ...LAYOUT, ...layout });
    if (leds !== undefined) this.leds = Uint8Array.from(atob(leds), c => c.charCodeAt(0));
    if (!this.waiting) this.waiting = requestAnimationFrame(() => { this.waiting = 0; this.draw(); });
  }
  draw() {
    const w = this.canvas?.clientWidth, ratio = devicePixelRatio || 1;
    if (!w) return;
    const h = Math.round(w * .56), g = this.canvas.getContext('2d');
    if (this.canvas.width !== Math.round(w * ratio)) { this.canvas.width = Math.round(w * ratio); this.canvas.height = Math.round(h * ratio); }
    g.setTransform(ratio, 0, 0, ratio, 0, 0);
    g.clearRect(0, 0, w, h);
    const tw = w * .62, th = tw * 9 / 16, x = (w - tw) / 2, y = (h - th) / 2, places = this.places ?? [], leds = this.leds ?? [];
    const colour = i => toScreen([0, 1, 2, 3].map(k => leds[i * 4 + k] ?? 0));
    g.globalCompositeOperation = 'lighter';
    // About 40 soft pools of light look the same as one per LED and cost much less.
    const step = Math.max(1, Math.round(places.length / 40)), radius = h * .34;
    for (let i = 0; i < places.length; i += step) {
      const near = places.slice(i, i + step).map((_, k) => colour(i + k)), c = [0, 1, 2].map(k => Math.round(Math.max(...near.map(v => v[k]))));
      if (!Math.max(...c)) continue;
      const p = places[i], cx = x + p.x * tw, cy = y + p.y * th, pool = g.createRadialGradient(cx, cy, 0, cx, cy, radius);
      pool.addColorStop(0, `rgba(${c}, .3)`);
      pool.addColorStop(1, `rgba(${c}, 0)`);
      g.fillStyle = pool;
      g.fillRect(cx - radius, cy - radius, radius * 2, radius * 2);
    }
    g.globalCompositeOperation = 'source-over';
    g.fillStyle = '#08090a'; g.strokeStyle = '#34343a'; g.lineWidth = 2;
    g.beginPath(); g.roundRect(x, y, tw, th, 4); g.fill(); g.stroke();
    places.forEach((p, i) => {
      g.fillStyle = `rgb(${colour(i).map(v => Math.round(Math.max(v, 30)))})`;
      g.beginPath(); g.arc(x - 5 + p.x * (tw + 10), y - 5 + p.y * (th + 10), 1.6, 0, 7); g.fill();
    });
  }
}
if (!customElements.get('afterglow-card')) {
  customElements.define('afterglow-card', AfterglowCard);
  (window.customCards ??= []).push({ type: 'afterglow-card', name: 'Afterglow', description: 'Live preview, status and modes of the lights behind your TV', preview: true, documentationURL: 'https://github.com/xstiff/afterglow' });
}
