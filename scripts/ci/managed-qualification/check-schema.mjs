// Fail before building rollback images. Both sets must start on the upgraded database.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';

const schema = JSON.parse(readFileSync(new URL('./schema.json', import.meta.url), 'utf8'));
const probe = 'Shared/ConduitLLM.Configuration/Data/SchemaVersionProbe.cs';

function pinnedSource(revision) {
  assert.match(revision, /^[0-9a-f]{40}$/);
  return execFileSync('git', ['show', `${revision}:${probe}`], { encoding: 'utf8' });
}

function check(role, source, expected) {
  const actual = source.match(/^\s*public const string Current\s*=\s*"([^"]+)";/m)?.[1];
  assert.ok(
    expected && actual === expected,
    `${role} schema mismatch. Found ${actual ?? 'unknown'}, expected ${expected} from schema.json.`,
  );
}

check('Previous migrator', pinnedSource(schema.previousRevision), schema.previous.at(-1));
check('Candidate APIs', readFileSync(probe, 'utf8'), schema.upgrade.at(-1));
check('Fallback APIs', pinnedSource(schema.fallbackRevision), schema.upgrade.at(-1));
