// Add-ons: other programs that can light the strip instead of the TV picture.
// To make one, add an entry to ADDONS. docs/ADDONS.md explains every part; node panel/test.mjs checks them.

// Talks to another device on the home network. Throws an Error with a message people can act on.
async function ask(name, address, path, method = 'GET', body) {
  let r;
  try {
    r = await fetch(`http://${address}${path}`, {
      method, signal: AbortSignal.timeout(8000),
      ...body && { headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) },
    });
  } catch { throw Error(`${name} does not answer at ${address}. Check the address and that ${name} is running.`); }
  const answer = await r.json().catch(() => null);
  if (!r.ok || !answer || answer.status === 'failed' || answer.status === 'error') throw Error(answer?.payload?.reason || answer?.message || `${name} gave an unexpected answer.`);
  return answer;
}

const withPort = (address, port) => address.includes(':') ? address : `${address}:${port}`;
export const isAddress = text => /^[a-z0-9]([a-z0-9.-]*[a-z0-9])?(:\d{1,5})?$/i.test(text);

// LedFx describes its effects itself. The description is large and does not change while it runs, so ask once.
const known = {};
const HIDDEN = ['Matrix', 'Diagnostic']; // effects for LED panels and for testing
const MAIN = ['gradient', 'sensitivity', 'speed', 'brightness']; // shown first, together with the colours
const ledfxAt = s => (...args) => ask('LedFx', withPort(s.address, 8888), ...args);
async function ledfxStrip(ledfx, address) {
  const [{ devices }, { virtuals }] = await Promise.all([ledfx('/api/devices'), ledfx('/api/virtuals')]);
  const device = Object.values(devices).find(d => d.type === 'ddp' && d.config.ip_address === address);
  return { device, strip: device && Object.values(virtuals).find(v => v.is_device === device.id) };
}
const stripPath = strip => `/api/virtuals/${encodeURIComponent(strip.id)}`;

export const ADDONS = [
  {
    id: 'ledfx',
    name: 'LedFx',
    about: 'Lights that move with music. Needs LedFx running on a computer or server at home.',
    site: 'https://www.ledfx.app',
    fields: [
      { key: 'address', label: 'LedFx IP address', placeholder: '192.168.1.60', check: v => isAddress(v) ? '' : 'Enter an address such as 192.168.1.60. Add a port if it is not 8888, for example 192.168.1.60:9000.' },
    ],
    open: s => `http://${withPort(s.address, 8888)}`,
    // Adds the strip to LedFx, or corrects it, and makes sure an effect is running.
    async connect(s, { address, port, leds }) {
      const ledfx = ledfxAt(s);
      let { device, strip } = await ledfxStrip(ledfx, address);
      if (!device) {
        await ledfx('/api/devices', 'POST', { type: 'ddp', config: { name: 'Afterglow', ip_address: address, port, pixel_count: leds } });
        ({ device, strip } = await ledfxStrip(ledfx, address));
      } else if (device.config.pixel_count !== leds || device.config.port !== port) await ledfx(`/api/devices/${encodeURIComponent(device.id)}`, 'PUT', { config: { ...device.config, port, pixel_count: leds } }); // all of it: LedFx saves only what it is sent
      if (!strip) throw Error('LedFx added the strip but does not list it. Restart LedFx and try again.');
      if (!strip.effect?.type && !strip.last_effect) await ledfx(`${stripPath(strip)}/effects`, 'POST', { type: 'energy', config: {} });
      else if (!strip.active) await ledfx(stripPath(strip), 'PUT', { active: true });
    },
    // The effect, what it listens to, and the settings of that effect
    async controls(s, { address }) {
      const ledfx = ledfxAt(s);
      const { strip } = await ledfxStrip(ledfx, address);
      if (!strip) throw Error('LedFx does not have this strip any more. Choose TV and then LedFx to add it again.');
      const { effects, colors } = known[s.address] ??= { effects: (await ledfx('/api/schema')).effects, colors: await ledfx('/api/colors') };
      const { type, config = {} } = strip.effect ?? {}, top = strip.config.frequency_max;
      const ranges = [[80, 'Deep bass'], [130, 'Bass'], [250, 'Bass, livelier'], [2000, 'Bass and voices'], [15000, 'Everything']];
      if (!ranges.some(([hz]) => hz === top)) ranges.push([top, `Up to ${top} Hz`]);
      const list = [
        { id: 'effect', label: 'Effect', type: 'choice', value: type, reload: true,
          options: Object.values(effects).filter(e => !HIDDEN.includes(e.category) || e.id === type).map(e => [e.id, e.name, e.category]).sort((a, b) => a[2].localeCompare(b[2]) || a[1].localeCompare(b[1])),
          set: value => ledfx(`${stripPath(strip)}/effects`, 'POST', { type: value }) },
        { id: 'range', label: 'Reacts to', type: 'choice', value: top, options: ranges,
          set: async value => {
            const now = (await ledfxStrip(ledfx, address)).strip.config;
            await ledfx('/api/virtuals', 'POST', { id: strip.id, config: { ...now, frequency_max: Number(value) } });
          } },
      ];
      const { schema, advanced_keys: advanced = [] } = effects[type] ?? {};
      const hex = v => /^#[0-9a-f]{6}$/i.test(v) ? v.toLowerCase() : colors.colors.builtin[v] ?? '#000000';
      for (const [key, p] of Object.entries(schema?.properties ?? {})) {
        const value = config[key] ?? p.default;
        if (key === 'advanced' || advanced.includes(key) || value === undefined) continue;
        const control = { id: key, label: p.title ?? key, hint: p.description || '', value, more: !MAIN.includes(key) && (p.type !== 'color' || key.startsWith('background')),
          set: v => ledfx(`${stripPath(strip)}/effects`, 'PUT', { type, config: { [key]: v } }) };
        if (p.type === 'color' && p.gradient) {
          const options = Object.entries({ ...colors.gradients.builtin, ...colors.gradients.user }).map(([name, g]) => [g, name]);
          if (!options.some(([g]) => g === value)) options.unshift([value, 'Current']);
          list.push({ ...control, type: 'choice', options });
        } else if (p.type === 'color') list.push({ ...control, type: 'color', value: hex(value) });
        else if (p.type === 'boolean') list.push({ ...control, type: 'switch' });
        else if (p.enum) list.push({ ...control, type: 'choice', options: p.enum.map(v => [v, v]) });
        else if ((p.type === 'number' || p.type === 'integer') && p.minimum !== undefined && p.maximum !== undefined)
          list.push({ ...control, type: 'range', min: p.minimum, max: p.maximum, step: p.type === 'integer' ? 1 : p.maximum - p.minimum <= 2 ? .01 : .1 });
      }
      return list;
    },
    waiting: 'LedFx is not sending colours, so the lights follow the TV picture. Choose an effect, or open LedFx to see what is wrong.',
  },
];
