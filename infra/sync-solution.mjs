import { execFileSync } from 'node:child_process'
import { readFileSync, writeFileSync } from 'node:fs'
import { dirname, posix, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const files = execFileSync('git', ['ls-files', '--cached', '-z'], {cwd:root, encoding:'utf8'})
  .split('\0').filter(Boolean).sort()
const solutions = files.filter(file => file.endsWith('.slnx'))
if (solutions.length !== 1) throw Error('Expected a single tracked solution.')
const solution = solutions[0]
const workspace = JSON.parse(readFileSync(resolve(root, solution.replace(/\.slnx$/, '.code-workspace')), 'utf8'))
if (!workspace.folders.some(folder => folder.path === '.') || workspace.settings['dotnet.defaultSolution'] !== solution)
  throw Error('Open the repo root and select the tracked solution in the VS Code workspace.')

const projects = files.filter(file => file.endsWith('.csproj'))
const included = new Set([...projects, solution])
for (const project of projects) {
  // Web SDK exclusions differ from the regular SDK. Ask MSBuild which paths are visible.
  const directory = posix.dirname(project)
  const result = execFileSync('dotnet', ['msbuild', project, '-nologo', '-verbosity:quiet',
    '-getItem:Compile,Content,None,EmbeddedResource'], {cwd:root, encoding:'utf8', maxBuffer:32*1024*1024})
  const { Items } = JSON.parse(result)
  for (const { Identity } of Object.values(Items).flat()) {
    const file = posix.join(directory, Identity.replaceAll('\\','/'))
    // Linked resources outside the project also belong in their original folder.
    if (file.startsWith(directory + '/')) included.add(file)
  }
}
const folders = new Map()
function folder(name) {
  if (!folders.has(name)) {
    const parent = posix.dirname(name)
    if (parent !== '.') folder(parent)
    folders.set(name, [])
  }
  return folders.get(name)
}
for (const file of files) {
  if (included.has(file)) continue
  const directory = posix.dirname(file)
  folder(directory === '.' ? 'Workspace' : directory).push(file)
}

const xml = value => value.replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;').replaceAll('>','&gt;')
const lines = ['<Solution>']
for (const project of projects) lines.push(`  <Project Path="${xml(project)}" />`)
for (const [name, items] of folders) {
  lines.push(`  <Folder Name="/${xml(name)}/">`)
  for (const item of items) lines.push(`    <File Path="${xml(item)}" />`)
  lines.push('  </Folder>')
}
lines.push('</Solution>', '')
const path = resolve(root, solution)
const expected = lines.join('\n')
const current = readFileSync(path, 'utf8').replaceAll('\r\n','\n')
if (current !== expected) {
  if (process.argv.includes('--check')) throw Error('Stage file changes and run node infra/sync-solution.mjs')
  writeFileSync(path, expected)
}
