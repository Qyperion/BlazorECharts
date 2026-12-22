import { EChartsError } from './errors.ts';

/** A theme, a locale or a map that the application declared in AddECharts. The value of a map is its URL. */
export interface DeclaredRegistration {
  readonly kind: 'theme' | 'locale' | 'map' | 'svg';
  readonly name: string;
  readonly value: unknown;
  readonly specialAreas?: unknown;
}

interface Registrar {
  registerTheme(name: string, theme: unknown): void;
  registerLocale(name: string, locale: unknown): void;
  registerMap(name: string, map: unknown, specialAreas?: unknown): void;
  getMap?(name: string): unknown;
}

interface MapSource {
  readonly url: string;
  readonly svg: boolean;
  readonly specialAreas: unknown;
}

/** The page's declared registrations. Every facade of the page brings the same ones; a map loads when options use it. */
export class DeclaredRegistrations {
  readonly #declared = new Map<string, string>();
  readonly #maps = new Map<string, MapSource>();
  readonly #loads = new Map<string, Promise<void>>();
  readonly #registered = new Set<string>();

  constructor(readonly baseURI: string) {}

  apply(runtime: unknown, registrations: readonly DeclaredRegistration[]): void {
    const registrar = runtime as Registrar;
    for (const { kind, name, value, specialAreas } of registrations) {
      // A repeated declaration must not undo what the application registered under that name since.
      const key = `${kind === 'svg' ? 'map' : kind}:${name}`;
      const content = JSON.stringify([kind, value, specialAreas ?? null]);
      if (this.#declared.get(key) === content)
        continue;

      this.#declared.set(key, content);
      if (kind === 'theme')
        registrar.registerTheme(name, value);
      else if (kind === 'locale')
        registrar.registerLocale(name, value);
      else {
        this.#maps.set(name, { url: new URL(value as string, this.baseURI).href, svg: kind === 'svg', specialAreas: specialAreas ?? undefined });
        this.#loads.delete(name);
      }
    }
  }

  /** The application registered this map itself, so its declaration is not needed. */
  registered(name: string): void {
    this.#registered.add(name);
  }

  /** Loads the declared maps that the options use and that the page does not have yet; undefined when there are none. */
  loadMaps(runtime: unknown, option: unknown): Promise<unknown> | undefined {
    if (!this.#maps.size)
      return undefined;

    const registrar = runtime as Registrar;
    const missing = [...usedMaps(option)].filter(name => this.#maps.has(name) && !this.#registered.has(name) && !registrar.getMap?.(name));
    return missing.length ? Promise.all(missing.map(name => this.#load(registrar, name))) : undefined;
  }

  #load(registrar: Registrar, name: string): Promise<void> {
    let load = this.#loads.get(name);
    if (!load) {
      load = this.#fetch(registrar, name, this.#maps.get(name)!);
      this.#loads.set(name, load);
    }

    return load;
  }

  async #fetch(registrar: Registrar, name: string, source: MapSource): Promise<void> {
    try {
      const response = await fetch(source.url);
      if (!response.ok)
        throw Error(`HTTP ${response.status}`);

      const map = source.svg ? { svg: await response.text() } : await response.json();
      if (!this.#registered.has(name)) {
        registrar.registerMap(name, map, source.specialAreas);
        this.#registered.add(name);
      }
    } catch (error) {
      // The next options that use the map try again.
      this.#loads.delete(name);
      throw new EChartsError('MapLoadFailed', `The map "${name}" could not be loaded from ${source.url}: ${String(error)}`, { cause: error });
    }
  }
}

function usedMaps(option: unknown, names = new Set<string>()): Set<string> {
  if (!option || typeof option !== 'object')
    return names;

  const { geo, series, baseOption, options, media } = option as Record<string, unknown>;
  for (const component of [geo, series].flat()) {
    const map = (component as { map?: unknown } | null | undefined)?.map;
    if (typeof map === 'string')
      names.add(map);
  }

  usedMaps(baseOption, names);
  for (const step of Array.isArray(options) ? options : [])
    usedMaps(step, names);

  for (const rule of Array.isArray(media) ? media : [])
    usedMaps((rule as { option?: unknown } | null)?.option, names);

  return names;
}
