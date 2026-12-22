import { header, quote, type CSharpConfiguration, type Shape } from './generation-model.ts';

type SignatureDoc = NonNullable<CSharpConfiguration['signatureDocs']>[number];

const parameterNames = (shape: Shape) => [...new Set((shape.signatures ?? []).flatMap(s => s.parameters.map(p => p.name)))];
const parameterList = (names: string[]) => names.length ? `with the parameters ${names.map(n => `<c>${n}</c>`).join(', ')}` : 'without parameters';
const lowerFirst = (text: string) => /^[A-Z][a-z ]/.test(text) ? text[0].toLowerCase() + text.slice(1) : text;
export const markup = (text: string) => text.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replace(/`([^`]+)`/g, '<c>$1</c>');

/** Descriptions of csharp.signatureDocs by signature name; an entry that does not fit the signatures is an error. */
export function signatureDocs(shapes: Shape[], docs: SignatureDoc[] = []): Map<string, SignatureDoc> {
  const signatures = new Map(shapes.filter(s => s.kind === 'function').map(s => [s.name!, s]));
  const result = new Map<string, SignatureDoc>();
  const errors: string[] = [];
  for (const doc of docs)
    for (const symbol of doc.symbols) {
      const shape = signatures.get(symbol);
      if (!shape)
        errors.push(`Stale signature doc: ${symbol}`);
      else if (parameterNames(shape).join() !== Object.keys(doc.parameters).join())
        errors.push(`Signature doc of ${symbol} describes (${Object.keys(doc.parameters).join(', ')}) instead of (${parameterNames(shape).join(', ')})`);

      if (result.has(symbol))
        errors.push(`Duplicate signature doc: ${symbol}`);

      if (!doc.summary.trim() || Object.values(doc.parameters).some(p => !p.trim()))
        errors.push(`Incomplete signature doc: ${symbol}`);

      result.set(symbol, doc);
    }

  if (errors.length)
    throw new Error(errors.join('\n'));

  return result;
}

/** The XML doc of a callback marker: what it is for, each parameter and the result. */
export function callbackDoc(doc: Omit<SignatureDoc, 'symbols'>): string {
  const names = Object.keys(doc.parameters);
  const lines = [
    `<summary>${markup(doc.summary)} Marks a browser callback ${parameterList(names)}.</summary>`,
    ...(names.length || doc.returns ? [
      '<remarks>',
      ...(names.length ? ['<list type="bullet">', ...names.map(n => `<item><description><c>${n}</c>: ${markup(doc.parameters[n])}.</description></item>`), '</list>'] : []),
      ...(doc.returns ? [`<para>Returns: ${markup(lowerFirst(doc.returns))}</para>`] : []),
      '</remarks>',
    ] : []),
  ];
  return lines.map(l => `/// ${l}\n`).join('');
}

export function emitSignature(shape: Shape, doc?: SignatureDoc): string {
  const documentation = doc ? callbackDoc(doc) : `/// <summary>Marks a browser callback ${parameterList(parameterNames(shape))}.</summary>\n`;
  return header + `namespace BlazorECharts.Values.Signatures;\n\n${documentation}public readonly struct ${shape.name} : IJsFunctionSignature\n{\n    /// <summary>Gets the stable upstream schema type identifier.</summary>\n    public static string Id => ${quote(shape.id)};\n}\n`;
}
