// Vitest fails on Windows when the terminal's path starts with a lower-case drive letter
// (c:\ rather than C:\), which editor terminals often use. This corrects it, then runs Vitest.
import { spawnSync } from 'node:child_process'

const cwd = process.cwd().replace(/^[a-z]:/, (drive) => drive.toUpperCase())
const { status } = spawnSync(process.execPath, ['node_modules/vitest/vitest.mjs', 'run', ...process.argv.slice(2)], { cwd, stdio: 'inherit' })
process.exit(status ?? 1)
