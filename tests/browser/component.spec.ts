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
