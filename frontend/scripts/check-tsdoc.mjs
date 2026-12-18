// Fails when an exported declaration under src/ has no TSDoc comment.
// oxlint's jsdoc rules validate the quality of comments that exist, but
// oxlint has no require-jsdoc rule, so presence is checked here instead.
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'

const srcDir = new URL('../src', import.meta.url).pathname
const files = readdirSync(srcDir, { recursive: true })
  .filter((name) => /\.(ts|tsx)$/.test(name))
  .map((name) => join(srcDir, name))

const problems = []

function isDocumented(lines, index) {
  let i = index - 1
  while (i >= 0 && lines[i].trim() === '') i -= 1
  return i >= 0 && lines[i].trim().endsWith('*/')
}

for (const file of files) {
  const lines = readFileSync(file, 'utf8').split('\n')
  lines.forEach((line, index) => {
    const named = line.match(/^export\s+(?:declare\s+)?(?:async\s+)?(?:function|class|const|let|var|type|interface|enum)\s+([A-Za-z_$][\w$]*)/)
    if (named && !isDocumented(lines, index)) {
      problems.push(`${file}:${index + 1} export ${named[1]} has no TSDoc comment`)
      return
    }
    const defaulted = line.match(/^export\s+default\s+([A-Za-z_$][\w$]*)\s*;?\s*$/)
    if (defaulted && !isDocumented(lines, index)) {
      const declaration = lines.findIndex((candidate) =>
        new RegExp(`^(?:async\\s+)?(?:function|class|const|let|var)\\s+${defaulted[1]}\\b`).test(candidate))
      if (declaration === -1 || !isDocumented(lines, declaration)) {
        problems.push(`${file}:${index + 1} default export ${defaulted[1]} has no TSDoc comment`)
      }
    }
  })
}

if (problems.length > 0) {
  console.error(problems.join('\n'))
  process.exit(1)
}
console.log(`TSDoc check passed for ${files.length} files under src/.`)
