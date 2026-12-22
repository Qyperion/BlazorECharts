import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { PageRuntime } from '../../../src/BlazorECharts/JavaScript/page-runtime.ts';

function fixture(width = 600) {
  const natives: any[] = [];
  const maps = new Map<string, unknown>();
  const runtime = {
    version: '6.1.0',
    graphic: {},
    use() {},
    dispose() {},
    registerTheme() {},
    registerLocale() {},
    registerMap: (name: string, map: unknown) => void maps.set(name, map),
    getMap: (name: string) => maps.get(name),
    connect() {},
    disconnect() {},
    getInstanceById() {},
    getInstanceByDom() {},
    init() {
      const native = {
        applied: [] as unknown[],
        disposed: false,
        setOption(option: { fail?: boolean }) {
          if (option.fail)
            throw Error('invalid option');

          this.applied.push(option);
        },
        getOption: () => ({}),
        resize() {},
        dispose() {
          this.disposed = true;
        },
      };
      natives.push(native);
      return native;
    },
  };
  const element = Object.assign(new EventTarget(), { clientWidth: width, clientHeight: 300, isConnected: true }) as unknown as HTMLElement;
  const page = new PageRuntime(async () => runtime, 'https://test.local/', 'https://test.local/ec.js');
  const callbacks = { invokeMethodAsync: async () => {} };
  const mount = (option: Record<string, unknown> | null) =>
    page.mountChart('a', { id: 'o', autoResize: true, generation: 3, server: false }, element, callbacks, null, {}, callbacks, option, {});
  return { page, natives, mount };
}

beforeEach(() => {
  const observer = class {
    observe() {}
    disconnect() {}
  };
  vi.stubGlobal('ResizeObserver', observer);
  vi.stubGlobal('MutationObserver', observer);
  vi.stubGlobal('document', Object.assign(new EventTarget(), { documentElement: {} }));
  vi.stubGlobal('getComputedStyle', () => ({ getPropertyValue: () => '' }));
});

afterEach(() => void vi.unstubAllGlobals());

describe('mountChart', () => {
  it('SizedContainer_GetsItsChartAndOptions_AsTheFirstCommand', async () => {
    // Arrange
    const { page, natives, mount } = fixture();
    await page.openFacade('a');

    // Act
    const { chart, applied } = mount({ series: [] });

    // Assert
    expect(applied).toBe(true);
    expect(natives[0].applied).toEqual([{ series: [] }]);
    expect(page.resourceStatistics()).toMatchObject({ charts: 1, observations: 1 });
    expect(() => page.setOption('a', chart!, { json: {}, bindings: [] }, {}, 3, 1, 1)).toThrow(/obsolete/);

    // Act
    page.setOption('a', chart!, { json: { next: true }, bindings: [] }, {}, 3, 2, 2);

    // Assert
    expect(natives[0].applied).toHaveLength(2);
  });

  it('HiddenContainer_IsOnlyObserved', async () => {
    // Arrange
    const { page, natives, mount } = fixture(0);
    await page.openFacade('a');

    // Act & Assert
    expect(mount({ series: [] })).toEqual({ chart: null, applied: false });
    expect(natives).toEqual([]);
    expect(page.resourceStatistics()).toMatchObject({ charts: 0, observations: 1 });
  });

  it('FailedOptions_LeaveNoChart', async () => {
    // Arrange
    const { page, natives, mount } = fixture();
    await page.openFacade('a');

    // Act & Assert
    expect(() => mount({ fail: true })).toThrow(/invalid option/);
    expect(natives[0].disposed).toBe(true);
    expect(page.resourceStatistics()).toMatchObject({ charts: 0, observations: 0, groupMembers: 0 });
  });

  it('OptionsWithADeclaredMap_FollowOnTheirOwn', async () => {
    // Arrange
    vi.stubGlobal('fetch', async () => new Response('', { status: 404 }));
    const { page, natives, mount } = fixture();
    await page.openFacade('a', {}, [], false, false, null, [{ kind: 'map', name: 'office', value: 'office.json' }]);

    // Act: the failed load must not become an unhandled rejection.
    const { chart, applied } = mount({ geo: { map: 'office' } });
    await new Promise(resolve => setTimeout(resolve, 0));

    // Assert
    expect(chart).not.toBeNull();
    expect(applied).toBe(false);
    expect(natives[0].applied).toEqual([]);
  });

  it('ReleasedObservation_TakesAlongTheChart_WhoseReplyWasLost', async () => {
    // Arrange
    const { page, natives, mount } = fixture();
    await page.openFacade('a');
    mount({ series: [] });

    // Act
    page.releaseObservation('a', 'o');

    // Assert
    expect(natives[0].disposed).toBe(true);
    expect(page.resourceStatistics()).toMatchObject({ charts: 0, observations: 0 });
  });
});
