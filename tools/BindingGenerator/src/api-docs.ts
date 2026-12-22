import { existsSync, readFileSync } from 'node:fs';
import { hash } from './resolve-types.ts';

interface DocNode {
  description?: string;
  properties?: Record<string, DocNode>;
  items?: DocNode;
}

export interface ApiDoc {
  summary?: string;
  href: string;
}

const decode = (s: string) => s.replace(/&#(\d+);/g, (_, code) => String.fromCodePoint(Number(code)))
  .replaceAll('&lt;', '<')
  .replaceAll('&gt;', '>')
  .replaceAll('&quot;', '"')
  .replaceAll('&amp;', '&');

/** The first sentence of an echarts-doc description: its first paragraph of text, without the ACTION/EVENT cross-link. */
export function firstSentence(html: string): string | undefined {
  for (const [, paragraph] of html.matchAll(/<p>([\s\S]*?)<\/p>/g)) {
    const text = decode(paragraph.replace(/^\s*<strong>(ACTION|EVENT):\s*<\/strong>\s*(<a [^>]*>[^<]*<\/a>)?/, '').replace(/<[^>]+>/g, ''))
      .replace(/\s+/g, ' ')
      .trim();
    if (!text)
      continue;

    const sentence = /^.*?[.!?](?=\s|$)/.exec(text)?.[0] ?? text;
    return sentence.endsWith('.') ? sentence : sentence + '.';
  }

  return undefined;
}

/** Abbreviations and versions whose period does not end a sentence. */
const inSentence = String.raw`\b(?:e\.g|i\.e|etc|vs|v?\d+(?:\.\d+)*)\.(?=\s)`;
const sentenceEnd = new RegExp('^(?:`[^`]*`|' + inSentence + '|[^`])*?(?:[.!?](?=\\s|$)|\u3002)', 'i');

/**
 * What an option is, from its echarts-doc description: the first sentence of text, with code in backticks. A version
 * note, an example and a list are not it, nor is a sentence that says nothing, such as "Options." or a link's remains "Radius of".
 */
export function optionSummary(html: string): string | undefined {
  const prose = html.replace(/<(blockquote|pre|table|ul|ol)\b[\s\S]*?<\/\1>/g, '');
  for (const [, paragraph] of prose.matchAll(/<p>([\s\S]*?)<\/p>/g)) {
    const text = decode(paragraph.replace(/<code[^>]*>([\s\S]*?)<\/code>/g, (_, code) => '`' + code.replaceAll('`', '') + '`').replace(/<[^>]+>/g, ''))
      .replaceAll('\uff0c', ', ')
      .replaceAll('\uff1a', ': ')
      .replace(/\s+/g, ' ')
      .trim();
    if (!text || /^since\b/i.test(text))
      continue;

    // What a list or an example would continue ends before it.
    const sentence = (sentenceEnd.exec(text)?.[0] ?? text)
      .replace(/[\s.:,;\u3002]+$/, '')
      .replace(/[\s,;(]+(for example|for instance|e\.g|such as|as follows|like this|like)$/i, '');
    if (!sentence.includes(' ') || /\b(of|see)$/i.test(sentence))
      return undefined;

    // A sentence of echarts-doc may start in lower case; an option name such as axisPointer or series-bar.data keeps its case.
    return (/^[a-z]+ /.test(sentence) ? sentence[0].toUpperCase() + sentence.slice(1) : sentence) + (/[!?]$/.test(sentence) ? '' : '.');
  }

  return undefined;
}

/**
 * The summaries of echarts-doc options by the `descriptionHash` of their schema records, from the pinned snapshot that
 * `npm run docs:acquire` writes. A hash that the snapshot does not have is an error, not a missing text.
 */
export function optionDocs(path = 'artifacts/generator/docs/option.json') {
  if (!existsSync(path))
    throw new Error(`Missing echarts-doc option snapshot ${path}: run npm run docs:acquire.`);

  const summaries = new Map<string, string | undefined>();
  const walk = (node: DocNode) => {
    const description = node.description ?? '';
    const key = hash(description);
    if (!summaries.has(key))
      summaries.set(key, optionSummary(description));

    for (const child of Object.values(node.properties ?? node.items?.properties ?? {}))
      walk(child);
  };
  walk((JSON.parse(readFileSync(path, 'utf8')) as { option: DocNode }).option);
  return (publicPath: string, descriptionHash?: string): string | undefined => {
    if (descriptionHash && !summaries.has(descriptionHash))
      throw new Error(`Stale echarts-doc option snapshot at ${publicPath}: run npm run docs:acquire.`);

    return descriptionHash ? summaries.get(descriptionHash) : undefined;
  };
}

/**
 * The echarts-doc API text of an event or action record, from the pinned snapshot that `npm run docs:acquire` writes.
 * The description must hash to the schema's `descriptionHash`: a snapshot of another echarts-doc commit is an error, not other docs.
 */
export function apiDocs(path = 'artifacts/generator/docs/api.json') {
  if (!existsSync(path))
    throw new Error(`Missing echarts-doc API snapshot ${path}: run npm run docs:acquire.`);

  const root = (JSON.parse(readFileSync(path, 'utf8')) as { option: DocNode }).option;
  const node = (path: string) => path.split('.').reduce<DocNode | undefined>((n, key) => n?.properties?.[key], root);
  return (publicPath: string, descriptionHash?: string): ApiDoc | undefined => {
    // The nine mouse events are records of their own under the "Mouse events" heading.
    const path = [publicPath, publicPath.replace(/^events\./, 'events.Mouse events.')].find(p => node(p));
    if (!path)
      return undefined;

    const description = node(path)!.description ?? '';
    if (descriptionHash && hash(description) !== descriptionHash)
      throw new Error(`Stale echarts-doc API snapshot at ${publicPath}: run npm run docs:acquire.`);

    return { summary: firstSentence(description), href: 'https://echarts.apache.org/en/api.html#' + path.replaceAll(' ', '%20') };
  };
}
