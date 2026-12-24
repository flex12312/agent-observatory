export type RunEvent = {
  eventId: string;
  operationId: string;
  parentId?: string | null;
  agentId?: string | null;
  timestamp: string;
  type: string;
  status: string;
  name?: string | null;
  durationMs?: number | null;
  usage?: { model: string; inputTokens?: number | null; outputTokens?: number | null } | null;
  metadata?: Record<string, unknown> | null;
};

export type Operation = {
  id: string;
  parentId: string | null;
  retryOf: string | null;
  name: string;
  kind: string;
  status: string;
  first: number;
  last: number;
  started: boolean;
  finished: boolean;
  durationMs: number | null;
  eventCount: number;
  errorCount: number;
};

const kinds: Record<string, string> = { run: "Запуск", agent: "Агент", modelCall: "Модель", toolCall: "Инструмент" };

export function buildOperations(events: RunEvent[]): Operation[] {
  const groups = new Map<string, RunEvent[]>();
  const retries = new Map<string, string>();
  const seen = new Set<string>();
  const sorted = [...events].sort((a, b) => Date.parse(a.timestamp) - Date.parse(b.timestamp) || a.eventId.localeCompare(b.eventId));
  for (const item of sorted) {
    if (seen.has(item.eventId)) continue;
    seen.add(item.eventId);
    const group = groups.get(item.operationId) ?? [];
    group.push(item);
    groups.set(item.operationId, group);
    if (item.type === "retry" && typeof item.metadata?.nextOperationId === "string")
      retries.set(item.metadata.nextOperationId, item.operationId);
  }

  return [...groups].map(([id, items]) => {
    const start = items.find(e => e.type.endsWith("Started"));
    const finish = items.filter(e => e.type.endsWith("Finished")).at(-1);
    const representative = start ?? finish ?? items[0];
    const kind = representative.type.replace(/Started$|Finished$/, "");
    const errors = items.filter(e => e.type === "error").length;
    return {
      id, parentId: representative.parentId ?? null, retryOf: retries.get(id) ?? null,
      name: items.find(e => e.name)?.name ?? items.find(e => e.usage?.model)?.usage?.model ?? kinds[kind] ?? "Операция",
      kind: kinds[kind] ?? "Операция", status: finish?.status ?? (errors ? "failed" : representative.status),
      first: Date.parse(start?.timestamp ?? items[0].timestamp),
      last: Date.parse(finish?.timestamp ?? items.at(-1)!.timestamp),
      started: Boolean(start), finished: Boolean(finish), durationMs: finish?.durationMs ?? null,
      eventCount: items.length, errorCount: errors,
    };
  });
}

export type GraphRow = { operation: Operation; depth: number; warning: string | null };

export function operationTree(operations: Operation[]): GraphRow[] {
  const byId = new Map(operations.map(op => [op.id, op]));
  const children = new Map<string, Operation[]>();
  const roots: Operation[] = [];
  const warnings = new Map<string, string>();

  for (const op of operations) {
    if (!op.parentId) { roots.push(op); continue; }
    if (!byId.has(op.parentId)) {
      roots.push(op); warnings.set(op.id, "Родитель не получен"); continue;
    }
    // Invalid causal links must not suppress nodes or recurse forever.
    const visited = new Set([op.id]);
    let ancestor: Operation | undefined = byId.get(op.parentId);
    let cycle = false;
    while (ancestor) {
      if (visited.has(ancestor.id)) { cycle = true; break; }
      visited.add(ancestor.id);
      ancestor = ancestor.parentId ? byId.get(ancestor.parentId) : undefined;
    }
    if (cycle) { roots.push(op); warnings.set(op.id, "Циклическая связь"); continue; }
    const siblings = children.get(op.parentId) ?? [];
    siblings.push(op);
    children.set(op.parentId, siblings);
  }

  const rows: GraphRow[] = [];
  function visit(op: Operation, depth: number) {
    rows.push({ operation: op, depth, warning: warnings.get(op.id) ?? null });
    for (const child of children.get(op.id) ?? []) visit(child, depth + 1);
  }
  for (const root of roots) visit(root, 0);
  return rows;
}

export function timelineBounds(operations: Operation[]) {
  if (operations.length === 0) return { start: 0, end: 1 };
  const start = Math.min(...operations.map(op => Math.min(op.first, op.last)));
  return { start, end: Math.max(start + 1, ...operations.map(op => Math.max(op.first, op.last))) };
}
