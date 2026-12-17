import Dexie, { type EntityTable } from 'dexie';
import {
  EndpointProfile,
  S1HistoryEntry,
  S1PresetDefinition,
} from '@/types/systemone';
import {
  GEMINI_API_BASE_URL,
  GEMINI_DECISIONS_MODEL,
  GEMINI_DECISIONS_PROFILE_ID,
} from './gemini-decisions';
import {
  FOUNDRY_BASE_URL_TEMPLATE,
  FOUNDRY_DEFAULT_DEPLOYMENT_NAME,
  MICROSOFT_DECISION_PROFILE_ID,
  resolveFoundryResourceUrl,
} from './microsoft-decision';
import { DEFAULT_PROFILES } from './presets';

class S1StudioDatabase extends Dexie {
  history!: EntityTable<S1HistoryEntry, 'id'>;
  customPresets!: EntityTable<S1PresetDefinition, 'id'>;
  profiles!: EntityTable<EndpointProfile, 'id'>;

  constructor() {
    super('S1StudioDatabase');
    this.version(1).stores({
      history: '++id, timestamp, profileName, model',
      customPresets: 'id, name, category, createdAt',
      profiles: 'id, name, baseUrl',
    });
  }
}

export const db = new S1StudioDatabase();

const PROFILES_STORAGE_KEY = 's1_studio_profiles_v1';
const ACTIVE_PROFILE_ID_KEY = 's1_studio_active_profile_id_v1';
const GEMINI_DEFAULT_MIGRATED_KEY = 's1_studio_gemini_decision_2_migrated';

export function loadProfilesFromLocalStorage(): EndpointProfile[] {
  if (typeof window === 'undefined') return DEFAULT_PROFILES;
  try {
    const raw = window.localStorage.getItem(PROFILES_STORAGE_KEY);
    const parsed: EndpointProfile[] = raw ? JSON.parse(raw) : DEFAULT_PROFILES;
    if (!Array.isArray(parsed) || parsed.length === 0) {
      return DEFAULT_PROFILES;
    }

    let changed = !raw;
    const migrateGeminiDefault = !window.localStorage.getItem(GEMINI_DEFAULT_MIGRATED_KEY);
    const legacyNameMap: Record<string, string> = {
      'Local Ollama (clef)': 'Local Ollama',
      'Ollama Cloud (clef:cloud)': 'Ollama Cloud',
      'TypeSafe AI (jev-1.13.0)': 'TypeSafe AI',
      'TypeSafe AI (jev-latest)': 'TypeSafe AI',
      'Cloudflare Workers AI (clef)': 'Cloudflare Workers AI',
      'Built-in Sandbox Simulator (Demo)': '內建沙盒模擬器(Demo)',
    };

    const normalized = parsed.map((p) => {
      let updated = p;
      if (legacyNameMap[updated.name]) {
        changed = true;
        updated = { ...updated, name: legacyNameMap[updated.name] };
      }

      if (updated.id === 'local-ollama-clef' && updated.useProxy) {
        changed = true;
        updated = { ...updated, useProxy: false };
      }

      if (updated.id === 'ollama-cloud-clef') {
        const nextModel =
          updated.defaultModel === 'clef:cloud' || !updated.defaultModel
            ? 'clef:27b'
            : updated.defaultModel;
        if (nextModel !== updated.defaultModel) {
          changed = true;
          updated = { ...updated, defaultModel: nextModel };
        }
      }

      if (updated.id === 'typesafe-ai-jev') {
        const nextModel =
          updated.defaultModel === 'jev-1.13.0' || !updated.defaultModel
            ? 'jev-latest'
            : updated.defaultModel;
        if (nextModel !== updated.defaultModel) {
          changed = true;
          updated = { ...updated, defaultModel: nextModel };
        }
      }

      // The app saves even unused built-ins. Never undo a later switch back to Decision 1.
      if (
        migrateGeminiDefault &&
        updated.id === GEMINI_DECISIONS_PROFILE_ID &&
        updated.baseUrl === GEMINI_API_BASE_URL &&
        !updated.apiKey &&
        !updated.useProxy &&
        updated.defaultModel === 'gemini-decision-1'
      ) {
        changed = true;
        updated = { ...updated, defaultModel: GEMINI_DECISIONS_MODEL };
      }

      const foundryResourceUrl = resolveFoundryResourceUrl(updated.baseUrl);
      if (foundryResourceUrl && foundryResourceUrl !== updated.baseUrl) {
        changed = true;
        updated = { ...updated, baseUrl: foundryResourceUrl };
      }

      if (
        updated.id === MICROSOFT_DECISION_PROFILE_ID &&
        updated.baseUrl === FOUNDRY_BASE_URL_TEMPLATE &&
        !updated.apiKey &&
        updated.defaultModel === 'Microsoft-Decision-1.1'
      ) {
        changed = true;
        updated = { ...updated, defaultModel: FOUNDRY_DEFAULT_DEPLOYMENT_NAME };
      }

      if (
        updated.id === 'cloudflare-workers-ai-clef' ||
        (updated.baseUrl || '').includes('api.cloudflare.com/client/v4/accounts/')
      ) {
        const acctMatch = (updated.baseUrl || '').match(
          /\/client\/v4\/accounts\/([^/]+)\/ai\/run/
        );
        const extractedAcct =
          updated.cloudflareAccountId !== undefined
            ? updated.cloudflareAccountId
            : acctMatch &&
                acctMatch[1] &&
                acctMatch[1] !== '$CLOUDFLARE_ACCOUNT_ID'
              ? acctMatch[1]
              : '';

        let cfModel = (updated.defaultModel || '').trim();
        if (
          cfModel === 'clef' ||
          cfModel === 'clef-omni' ||
          cfModel === 'clef-flash'
        ) {
          cfModel = `@cf/cloudflare/${cfModel}`;
        } else if (!cfModel.startsWith('@cf/cloudflare/')) {
          cfModel = '@cf/cloudflare/clef';
        }

        const acctForUrl = extractedAcct.trim() || '$CLOUDFLARE_ACCOUNT_ID';
        const nextBaseUrl = `https://api.cloudflare.com/client/v4/accounts/${acctForUrl}/ai/run/${cfModel}`;

        if (
          updated.cloudflareAccountId !== extractedAcct ||
          updated.defaultModel !== cfModel ||
          updated.baseUrl !== nextBaseUrl
        ) {
          changed = true;
          updated = {
            ...updated,
            cloudflareAccountId: extractedAcct,
            defaultModel: cfModel,
            baseUrl: nextBaseUrl,
          };
        }
      }

      return updated;
    });

    // Merge any newly added built-in DEFAULT_PROFILES (e.g. cloudflare-workers-ai-clef)
    const existingIds = new Set(normalized.map((p) => p.id));
    const missingDefaults = DEFAULT_PROFILES.filter(
      (dp) => !existingIds.has(dp.id)
    );
    if (missingDefaults.length > 0) {
      changed = true;
      const simIdx = normalized.findIndex(
        (p) => p.id === 's1-builtin-simulator'
      );
      if (simIdx >= 0) {
        normalized.splice(simIdx, 0, ...missingDefaults);
      } else {
        normalized.push(...missingDefaults);
      }
    }

    if (changed) {
      window.localStorage.setItem(
        PROFILES_STORAGE_KEY,
        JSON.stringify(normalized)
      );
    }
    if (migrateGeminiDefault) {
      window.localStorage.setItem(GEMINI_DEFAULT_MIGRATED_KEY, '1');
    }

    return normalized;
  } catch {
    return DEFAULT_PROFILES;
  }
}

export function saveProfilesToLocalStorage(profiles: EndpointProfile[]): void {
  if (typeof window === 'undefined') return;
  try {
    window.localStorage.setItem(PROFILES_STORAGE_KEY, JSON.stringify(profiles));
  } catch (e) {
    console.error('Failed to save profiles to localStorage:', e);
  }
}

export function loadActiveProfileId(): string {
  if (typeof window === 'undefined') return DEFAULT_PROFILES[0].id;
  return (
    window.localStorage.getItem(ACTIVE_PROFILE_ID_KEY) || DEFAULT_PROFILES[0].id
  );
}

export function saveActiveProfileId(id: string): void {
  if (typeof window === 'undefined') return;
  window.localStorage.setItem(ACTIVE_PROFILE_ID_KEY, id);
}

/**
 * Record a test run in IndexedDB and enforce the 50-item maximum history cap.
 */
export async function addHistoryEntry(
  entry: Omit<S1HistoryEntry, 'id'>
): Promise<number | undefined> {
  try {
    const id = await db.history.add(entry as S1HistoryEntry);
    const totalCount = await db.history.count();
    if (totalCount > 50) {
      const oldest = await db.history
        .orderBy('timestamp')
        .limit(totalCount - 50)
        .primaryKeys();
      await db.history.bulkDelete(oldest);
    }
    return id;
  } catch (err) {
    console.error('Failed to add history entry to IndexedDB:', err);
    return undefined;
  }
}

export async function clearAllHistory(): Promise<void> {
  await db.history.clear();
}

export async function deleteHistoryEntry(id: number): Promise<void> {
  await db.history.delete(id);
}

export async function loadCustomPresets(): Promise<S1PresetDefinition[]> {
  try {
    return await db.customPresets.orderBy('createdAt').reverse().toArray();
  } catch (err) {
    console.error('Failed to load custom presets from IndexedDB:', err);
    return [];
  }
}

export async function saveCustomPreset(
  preset: S1PresetDefinition
): Promise<void> {
  await db.customPresets.put(preset);
}

export async function deleteCustomPreset(id: string): Promise<void> {
  await db.customPresets.delete(id);
}
