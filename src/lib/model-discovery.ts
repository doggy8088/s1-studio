import { isTypeSafeApiUrl } from './typesafe';

/** TypeSafe publishes the account's model names at a single endpoint. */
export function modelDiscoveryUrls(root: string): string[] {
  const primary = `${root}/v1/models`;
  return isTypeSafeApiUrl(root)
    ? [primary]
    : [primary, `${root}/models`, `${root}/api/tags`];
}

/** Preserve API order and names in both direct mode and the two proxies. */
export function extractModelNames(payload: unknown, root: string): string[] {
  if (!payload || typeof payload !== 'object') return [];
  const obj = payload as Record<string, unknown>;
  const typeSafe = isTypeSafeApiUrl(root);
  const list = typeSafe
    ? obj.models
    : [payload, obj.data, obj.models, obj.result].find(Array.isArray);
  if (!Array.isArray(list)) return [];

  const names = new Set<string>();
  for (const item of list) {
    const value =
      typeof item === 'string'
        ? item
        : typeSafe
          ? item?.name
          : item?.id ?? item?.name ?? item?.model;
    if (typeof value !== 'string') continue;
    const name = value.trim();
    if (name && (typeSafe || /(clef|jev)/i.test(name))) names.add(name);
  }
  return [...names];
}
