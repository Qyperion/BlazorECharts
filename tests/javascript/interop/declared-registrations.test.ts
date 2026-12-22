import { afterEach, describe, expect, it, vi } from 'vitest';
import { DeclaredRegistrations } from '../../../src/BlazorECharts/JavaScript/declared-registrations.ts';
import { PageRuntime } from '../../../src/BlazorECharts/JavaScript/page-runtime.ts';

function registrar() {
  const maps = new Map<string, unknown>();
  return {
    version: '6.1.0',
    themes: [] as unknown[],
    locales: [] as unknown[],
    maps,
    applied: [] as unknown[],
    graphic: {},
    use() {},
    dispose() {},
    connect() {},
    disconnect() {},
    getInstanceById() {},
    getInstanceByDom() {},
    registerTheme(...args: unknown[]) {
      this.themes.push(args);
    },
    registerLocale(...args: unknown[]) {
      this.locales.push(args);
    },
    registerMap: (name: string, map: unknown, areas?: unknown) => void maps.set(name, { map, areas }),
    getMap: (name: string) => maps.get(name),
    init() {
      const { applied } = this;
      return {
        setOption: (option: unknown) => void applied.push(option),
        getOption: () => ({}),
        dispose() {},
        resize() {},
      };
    },
  };
}

const respond = (respondTo: (url: string) => Response | Promise<Response>) => {
  const fetching = vi.fn(async (url: string) => respondTo(url));
  vi.stubGlobal('fetch', fetching);
  return fetching;
};

const office = { kind: 'map', name: 'office', value: 'maps/office.json', specialAreas: { Roof: { left: 1 } } } as const;

afterEach(() => void vi.unstubAllGlobals());

describe('declared registrations', () => {
  it('RepeatedDeclaration_DoesNotUndoALaterRegistration', () => {
    // Arrange
    const runtime = registrar();
    const declared = new DeclaredRegistrations('https://test.local/');
    const theme = { kind: 'theme', name: 'dusk', value: { color: ['red'] } } as const;

    // Act
    declared.apply(runtime, [theme, { kind: 'locale', name: 'DE', value: { time: {} } }]);
    declared.apply(runtime, [{ ...theme, value: { color: ['red'] } }]);

    // Assert
    expect(runtime.themes).toEqual([['dusk', { color: ['red'] }]]);
    expect(runtime.locales).toEqual([['DE', { time: {} }]]);

    // Act
    declared.apply(runtime, [{ ...theme, value: { color: ['blue'] } }]);

    // Assert
    expect(runtime.themes).toHaveLength(2);
  });

  it('Maps_LoadOnce_WhereverTheOptionsNameThem', async () => {
    // Arrange
    const fetching = respond(url => new Response(url.endsWith('.svg') ? '<svg/>' : '{"features":[]}'));
    const runtime = registrar();
    const declared = new DeclaredRegistrations('https://test.local/app/');
    declared.apply(runtime, [
      office,
      { kind: 'svg', name: 'floor', value: '/floor.svg' },
      { kind: 'map', name: 'step', value: 'step.json' },
      { kind: 'map', name: 'narrow', value: 'narrow.json' },
      { kind: 'map', name: 'unused', value: 'unused.json' },
    ]);

    // Act
    expect(declared.loadMaps(runtime, { series: [{ type: 'bar', map: 5 }, null], geo: { map: 'unknown' } })).toBeUndefined();
    const option = {
      baseOption: { geo: [{ map: 'floor' }], series: { type: 'map', map: 'office' } },
      options: [{ series: [{ map: 'step' }] }],
      media: [{ option: { geo: { map: 'narrow' } } }],
    };
    await Promise.all([declared.loadMaps(runtime, option), declared.loadMaps(runtime, option)]);

    // Assert
    expect(fetching.mock.calls.map(([url]) => url).sort()).toEqual([
      'https://test.local/app/maps/office.json', 'https://test.local/app/narrow.json', 'https://test.local/app/step.json', 'https://test.local/floor.svg',
    ]);
    expect(runtime.maps.get('office')).toEqual({ map: { features: [] }, areas: { Roof: { left: 1 } } });
    expect(runtime.maps.get('floor')).toEqual({ map: { svg: '<svg/>' }, areas: undefined });
    expect(declared.loadMaps(runtime, option)).toBeUndefined();
  });

  it('MapOfTheApplication_IsUsedInsteadOfTheDeclaredOne', () => {
    // Arrange
    const fetching = respond(() => new Response('{}'));
    const runtime = registrar();
    const declared = new DeclaredRegistrations('https://test.local/');
    declared.apply(runtime, [office, { kind: 'svg', name: 'floor', value: 'floor.svg' }]);

    // Act
    runtime.registerMap('office', {});
    declared.registered('floor');

    // Assert
    expect(declared.loadMaps(runtime, { geo: { map: 'floor' }, series: [{ map: 'office' }] })).toBeUndefined();
    expect(fetching).not.toHaveBeenCalled();
  });

  it('SetOption_WaitsForItsMap_AndAFailedMapIsRequestedAgain', async () => {
    // Arrange
    let status = 404;
    const fetching = respond(() => new Response('{"features":[]}', { status }));
    const runtime = registrar();
    const page = new PageRuntime(async () => runtime, 'https://test.local/', 'https://test.local/ec.js');
    await page.openFacade('a', {}, [], false, false, null, [office]);
    const id = page.createChart('a', {} as HTMLElement, null, {})!;
    const apply = () => page.setOption('a', id, { json: { geo: { map: 'office' } }, bindings: [] }, {});

    // Act & Assert
    await expect(apply()).rejects.toThrow(/^\[MapLoadFailed\] The map "office" could not be loaded from https:\/\/test\.local\/maps\/office\.json: Error: HTTP 404$/);
    expect(runtime.applied).toEqual([]);

    // Act
    status = 200;
    await apply();

    // Assert
    expect(fetching).toHaveBeenCalledTimes(2);
    expect(runtime.applied).toEqual([{ geo: { map: 'office' } }]);
    expect(runtime.maps.has('office')).toBe(true);
  });

  it('DisposedChart_DoesNotWaitForItsMap', async () => {
    // Arrange
    const response = Promise.withResolvers<Response>();
    respond(() => response.promise);
    const runtime = registrar();
    const page = new PageRuntime(async () => runtime, 'https://test.local/', 'https://test.local/ec.js');
    await page.openFacade('a', {}, [], false, false, null, [office]);
    const id = page.createChart('a', {} as HTMLElement, null, {})!;
    const applying = expect(page.setOption('a', id, { json: { geo: { map: 'office' } }, bindings: [] }, {})).rejects.toThrow(/disposed/i);

    // Act
    page.disposeChart('a', id);

    // Assert
    await applying;
    expect(runtime.applied).toEqual([]);
    response.resolve(new Response('{}'));
  });
});
