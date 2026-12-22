import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { optionDocs, optionSummary } from '../../../tools/BindingGenerator/src/api-docs.ts';
import { emitSignature, signatureDocs } from '../../../tools/BindingGenerator/src/emit-signatures.ts';
import type { Shape } from '../../../tools/BindingGenerator/src/generation-model.ts';
import { hash } from '../../../tools/BindingGenerator/src/resolve-types.ts';
import { baselineGeneration } from './baseline.ts';

describe('echarts-doc option summaries', () => {
  it.each([
    ['<p>The maximum value of axis.</p><p>It can be set to a special value.</p>', 'The maximum value of axis.'],
    ['<p>Set this to <code class="codespan">false</code> to prevent the axis from showing. More.</p>', 'Set this to `false` to prevent the axis from showing.'],
    ['<p>border color, whose format is similar to that of <code>color</code></p>', 'Border color, whose format is similar to that of `color`.'],
    ['<p>axisPointer settings on the axis.</p>', 'axisPointer settings on the axis.'],
    ['<p>Padding of the text fragment, for example:</p><ul><li>1</li></ul>', 'Padding of the text fragment.'],
    ['<p>Only in numerical axis, i.e., type: &#39;value&#39;. More.</p>', "Only in numerical axis, i.e., type: 'value'."],
    ['<blockquote><p>Since v5.0.0</p></blockquote><p>Since v5.0.0</p><p>Whether to enable jitter?</p>', 'Whether to enable jitter?'],
    ['<p>Minor split lines of axis in the grid area\u3002It will align to the minorTick.</p>', 'Minor split lines of axis in the grid area.'],
  ])('OptionSummary_%#_IsTheFirstSentenceOfText', (html, expected) => {
    // Act & Assert
    expect(optionSummary(html)).toBe(expected);
  });

  it.each(['', '<p>Options.</p>', '<p>Radius of <a href="#"></a></p>', '<pre><code>a: 1</code></pre>'])('OptionSummary_WithoutMeaning_IsUndefined %#', html => {
    // Act & Assert
    expect(optionSummary(html)).toBeUndefined();
  });
});

describe('echarts-doc option snapshot', () => {
  let directory: string;

  beforeEach(() => directory = mkdtempSync(join(tmpdir(), 'option-docs-')));
  afterEach(() => rmSync(directory, { recursive: true, force: true }));

  it('OptionDocs_FindsTheDescriptionByItsHash_AndRejectsAnotherSnapshot', () => {
    // Arrange
    const description = '<p>Name of axis.</p>';
    const path = join(directory, 'option.json');
    writeFileSync(path, JSON.stringify({ option: { properties: { xAxis: { items: { properties: { name: { description } } } } } } }));

    // Act
    const summary = optionDocs(path);

    // Assert
    expect(summary('option.xAxis.name', hash(description))).toBe('Name of axis.');
    expect(summary('option.xAxis.undescribed')).toBeUndefined();
    expect(() => summary('option.xAxis.name', hash('other'))).toThrow('Stale echarts-doc option snapshot at option.xAxis.name');
    expect(() => optionDocs(join(directory, 'missing.json'))).toThrow('npm run docs:acquire');
  });
});

describe('callback descriptions', () => {
  const signature = (name: string, ...parameters: string[]): Shape => ({
    id: 'type:' + name,
    kind: 'function',
    name,
    cs: `JsFunction<${name}>`,
    signatures: [{ parameters: parameters.map(p => ({ name: p, type: 'type:any' })), returnType: 'type:any' }],
  } as unknown as Shape);

  it('SignatureDoc_WritesPurposeParametersAndResult', () => {
    // Arrange
    const shape = signature('BoundSignature', 'extent');
    const docs = signatureDocs([shape], [{ symbols: ['BoundSignature'], summary: 'Computes a bound.', parameters: { extent: '`{ min, max }`' }, returns: 'The bound.' }]);

    // Act
    const code = emitSignature(shape, docs.get('BoundSignature'));

    // Assert
    expect(code).toContain('/// <summary>Computes a bound. Marks a browser callback with the parameters <c>extent</c>.</summary>');
    expect(code).toContain('<c>extent</c>: <c>{ min, max }</c>.');
    expect(code).toContain('<para>Returns: the bound.</para>');
    expect(emitSignature(shape)).toContain('/// <summary>Marks a browser callback with the parameters <c>extent</c>.</summary>');
  });

  it('SignatureDoc_ThatDoesNotFit_IsAnError', () => {
    // Arrange
    const shapes = [signature('A', 'x'), signature('B')];
    const doc = { summary: 'A.', parameters: { x: 'x' } };

    // Act & Assert
    expect(() => signatureDocs(shapes, [{ ...doc, symbols: ['Missing'] }])).toThrow('Stale signature doc: Missing');
    expect(() => signatureDocs(shapes, [{ ...doc, symbols: ['B'] }])).toThrow('Signature doc of B describes (x) instead of ()');
    expect(() => signatureDocs(shapes, [{ ...doc, symbols: ['A', 'A'] }])).toThrow('Duplicate signature doc: A');
    expect(() => signatureDocs(shapes, [{ ...doc, summary: ' ', symbols: ['A'] }])).toThrow('Incomplete signature doc: A');
  });

  it('EveryGeneratedSignature_IsDescribed', () => {
    // Act
    const result = baselineGeneration();

    // Assert
    expect(result.warnings.filter(w => w.startsWith('UNDOCUMENTED_CSHARP_SIGNATURE'))).toEqual([]);
    expect(result.files.get('src/BlazorECharts/Options/Generated/YAxisValueOption.cs')).toContain('Gets or sets <c>max</c>. The maximum value of axis.');
    expect(readFileSync('src/BlazorECharts.WordCloud/Options/Generated/WordCloudSeriesOption.g.cs', 'utf8')).not.toContain('exact upstream');
  });
});
