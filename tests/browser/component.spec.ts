import { test, expect, type Page } from '@playwright/test';

async function open(page: Page, mode: string) {
  await page.goto(`/harness/component/${mode}`);
  await expect(page.getByTestId('interactive')).toHaveText('True');
}

const click = (page: Page, name: string) => page.getByRole('button', { name, exact: true }).click();

async function ready(page: Page, count = 1) {
  await expect(page.getByTestId('ready-count')).toHaveText(String(count));
  await expect(page.locator('.component-chart')).toHaveAttribute('data-chart-state', 'Ready');
}

const chart = (page: Page) => page.evaluate(async () => {
  const ec = await import(new URL('_content/BlazorECharts/js/echarts-6.1.0.js', document.baseURI).href);
  const native = ec.getInstanceByDom(document.querySelector('.component-chart'));
  return {
    animating: !native.getZr().animation.isFinished(),
    width: native.getWidth(),
    data: native.getOption().series[0].data,
  };
});

const pair = (page: Page) => page.evaluate(async () => {
  const ec = await import(new URL('_content/BlazorECharts/js/echarts-6.1.0.js', document.baseURI).href);
  const [first, second] = ['.pair-first', '.pair-second'].map(selector => ec.getInstanceByDom(document.querySelector(selector)));
  return {
    loading: first?._loadingFX?.childAt(1).style.text ?? first?._loadingFX?.childAt(1).getTextContent()?.style.text ?? null,
    series: first?.getOption()?.series?.length ?? 0,
    renderer: first?.getZr().painter.getType(),
    groups: [first?.group, second?.group],
    listening: first ? !first.isSilent('click') : false,
  };
});

// For each chart of the pair, whether a highlight in the second one left it alone.
const untouchedByHighlight = (page: Page) => page.evaluate(async () => {
  const ec = await import(new URL('_content/BlazorECharts/js/echarts-6.1.0.js', document.baseURI).href);
  const charts = ['.pair-first', '.pair-second'].map(selector => ec.getInstanceByDom(document.querySelector(selector)));
  const seen = charts.map(native => {
    const raised: boolean[] = [];
    native.on('highlight', () => raised.push(true));
    return raised;
  });
  charts[1].dispatchAction({ type: 'highlight', seriesIndex: 0, dataIndex: 0 });
  await new Promise(resolve => setTimeout(resolve, 100));
  for (const native of charts)
    native.off('highlight');

  return seen.map(raised => raised.length === 0);
});

async function clickBar(page: Page, index: number) {
  const [x, y] = await page.evaluate(async (at: number) => {
    const ec = await import(new URL('_content/BlazorECharts/js/echarts-6.1.0.js', document.baseURI).href);
    return ec.getInstanceByDom(document.querySelector('.pair-first')).convertToPixel({ gridIndex: 0 }, [at, 0.2]) as number[];
  }, index);
  await page.locator('.pair-first').click({ position: { x, y } });
}

// Two frames after the chart is ready, its ResizeObserver has reported the size that it started with.
const settle = (page: Page) => page.evaluate(() =>
  new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => setTimeout(resolve, 100)))));

for (const mode of ['server', 'wasm']) {
  test(`${mode}: FirstAnimation_SurvivesTheFirstSizeReport_AndANewSizeStillApplies`, async ({ page }) => {
    // Arrange
    await open(page, mode);

    // Act
    await click(page, 'Mount chart');
    await ready(page);
    await settle(page);

    // Assert
    expect(await chart(page)).toMatchObject({ animating: true, width: 600 });

    // Act
    await click(page, 'Narrow container');

    // Assert
    await expect.poll(async () => (await chart(page)).width).toBe(450);
  });

  test(`${mode}: BrokenOptions_AreReportedOnce_AndValidOptionsApply`, async ({ page }) => {
    // Arrange
    await open(page, mode);
    await click(page, 'Mount chart');
    await ready(page);

    // Act
    await click(page, 'Broken options');

    // Assert
    await expect(page.getByTestId('last-error')).toHaveText('ChartUpdateFailed setOption');

    // Act
    await click(page, 'Valid options');

    // Assert
    await expect.poll(async () => (await chart(page)).data).toEqual([1, 5, 2]);
    await expect(page.getByTestId('error-count')).toHaveText('1');
    await expect(page.locator('.component-chart')).toHaveAttribute('data-chart-state', 'Ready');
  });

  test(`${mode}: LoadingParameter_CoversTheChartBeforeAndAfterItsData`, async ({ page }) => {
    // Arrange
    await open(page, mode);

    // Act
    await click(page, 'Mount pair');

    // Assert
    await expect(page.getByTestId('ready-count')).toHaveText('1');
    await expect.poll(() => pair(page)).toMatchObject({ loading: 'Wait', series: 0 });
    await expect(page.locator('.pair-first')).toHaveAttribute('data-chart-state', 'Initializing');

    // Act
    await click(page, 'Data arrived');

    // Assert
    await expect(page.getByTestId('ready-count')).toHaveText('2');
    await expect.poll(() => pair(page)).toMatchObject({ loading: null, series: 1 });

    // Act: a recreated chart shows the animation again.
    await click(page, 'Load again');
    await expect.poll(() => pair(page)).toMatchObject({ loading: 'Wait', renderer: 'canvas' });
    await click(page, 'Toggle renderer');

    // Assert
    await expect.poll(() => pair(page)).toMatchObject({ loading: 'Wait', series: 1, renderer: 'svg' });
    await expect(page.getByTestId('error-count')).toHaveText('0');
  });

  test(`${mode}: GroupParameter_ConnectsTheCharts_UntilOneLeaves`, async ({ page }) => {
    // Arrange
    await open(page, mode);
    await click(page, 'Mount pair');
    await click(page, 'Data arrived');
    await expect(page.getByTestId('ready-count')).toHaveText('2');
    await expect.poll(async () => (await pair(page)).groups).toEqual(['pair', 'pair']);

    // Act & Assert
    expect(await untouchedByHighlight(page)).toEqual([false, false]);

    // Act
    await click(page, 'Leave group');
    await expect.poll(async () => (await pair(page)).groups).toEqual(['', 'pair']);

    // Assert
    expect(await untouchedByHighlight(page)).toEqual([true, false]);
    await expect(page.getByTestId('error-count')).toHaveText('0');
  });

  test(`${mode}: ChildEvents_ReachTheirHandlers_AndFollowARecreatedChart`, async ({ page }) => {
    // Arrange
    await open(page, mode);
    await click(page, 'Mount pair');
    await click(page, 'Data arrived');
    await expect(page.getByTestId('ready-count')).toHaveText('2');

    // Act
    await clickBar(page, 1);

    // Assert
    await expect(page.getByTestId('clicked')).toHaveText('B 1');
    await expect(page.getByTestId('pointer')).not.toHaveText('0');

    // Act
    await click(page, 'Toggle renderer');
    await expect.poll(async () => (await pair(page)).renderer).toBe('svg');
    await clickBar(page, 0);

    // Assert
    await expect(page.getByTestId('clicked')).toHaveText('A 0');

    // Act
    await click(page, 'Stop listening');
    await expect.poll(async () => (await pair(page)).listening).toBe(false);
    await clickBar(page, 1);
    await settle(page);

    // Assert
    await expect(page.getByTestId('clicked')).toHaveText('A 0');
    await expect(page.getByTestId('error-count')).toHaveText('0');
  });

  test(`${mode}: DeepTree_RoundTripsThroughGetOption`, async ({ page }) => {
    // Arrange
    await open(page, mode);
    await click(page, 'Deep tree');
    await click(page, 'Mount chart');
    await ready(page);

    // Act
    await click(page, 'Read tree');

    // Assert
    await expect(page.getByTestId('tree-levels')).toHaveText('40');
    await expect(page.getByTestId('error-count')).toHaveText('0');
  });

  test(`${mode}: ValidOptions_RecoverAChartThatFailedWithItsFirstOptions`, async ({ page }) => {
    // Arrange
    await open(page, mode);
    await click(page, 'Broken options');

    // Act
    await click(page, 'Mount chart');

    // Assert
    await expect(page.locator('.component-chart')).toHaveAttribute('data-chart-state', 'Failed');
    await expect(page.getByTestId('last-error')).toHaveText('ChartInitializationFailed initialize');

    // Act
    await click(page, 'Valid options');

    // Assert
    await ready(page);
    expect((await chart(page)).data).toEqual([1, 5, 2]);
    await expect(page.getByTestId('error-count')).toHaveText('1');
  });
}
