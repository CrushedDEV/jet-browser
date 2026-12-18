// Ensambla los recursos de scriptlets y redirecciones de uBlock Origin en el formato
// `Resource` de adblock-rust (igual que hace Brave), y los une con los recursos propios
// de Brave. El código de uBO se ANALIZA con acorn, nunca se ejecuta.
//
// uso: node build-resources.mjs <carpeta uBlock> <resources-brave.json> <salida.json>
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';

const require = createRequire(process.env.ACORN_DIR ? path.join(process.env.ACORN_DIR, 'x.js') : import.meta.url);
const acorn = require('acorn');

const [uboDir, braveJson, outJson] = process.argv.slice(2);
const resDir = path.join(uboDir, 'src/js/resources');
const parse = (src) => acorn.parse(src, { ecmaVersion: 'latest', sourceType: 'module' });

// Valor literal de un nodo AST (strings, booleanos, arrays, objetos simples).
function literal(node) {
  switch (node.type) {
    case 'Literal': return node.value;
    case 'Identifier': return { $id: node.name }; // dependencias por referencia (formato nuevo de uBO)
    case 'TemplateLiteral': return node.quasis.map((q) => q.value.cooked).join('');
    case 'ArrayExpression': return node.elements.map(literal);
    case 'ObjectExpression': {
      const o = {};
      for (const p of node.properties) o[p.key.name ?? p.key.value] = literal(p.value);
      return o;
    }
    default: return undefined;
  }
}

// 1) Todas las funciones declaradas en los módulos de recursos, y los registros.
const functions = new Map();
const registrations = [];
function walk(node, visit) {
  if (!node || typeof node.type !== 'string') return;
  visit(node);
  for (const k in node) {
    const v = node[k];
    if (Array.isArray(v)) v.forEach((c) => walk(c, visit));
    else if (v && typeof v.type === 'string') walk(v, visit);
  }
}
for (const file of fs.readdirSync(resDir).filter((f) => f.endsWith('.js'))) {
  const src = fs.readFileSync(path.join(resDir, file), 'utf8');
  const ast = parse(src);
  walk(ast, (n) => {
    if (n.type === 'FunctionDeclaration' && n.id) functions.set(n.id.name, src.slice(n.start, n.end));
    if (n.type === 'CallExpression' && n.callee.type === 'Identifier' && n.callee.name === 'registerScriptlet'
      && n.arguments[0]?.type === 'Identifier' && n.arguments[1]?.type === 'ObjectExpression') {
      registrations.push({ fn: n.arguments[0].name, details: literal(n.arguments[1]) });
    }
    // Formato antiguo: builtinScriptlets.push({ name, fn: ident, dependencies, ... })
    if (n.type === 'CallExpression' && n.callee.type === 'MemberExpression'
      && n.callee.object.name === 'builtinScriptlets' && n.callee.property.name === 'push'
      && n.arguments[0]?.type === 'ObjectExpression') {
      const obj = n.arguments[0];
      const fnProp = obj.properties.find((p) => (p.key.name ?? p.key.value) === 'fn');
      if (fnProp?.value.type === 'Identifier') registrations.push({ fn: fnProp.value.name, details: literal(obj) });
    }
  });
}

// Nombre registrado de cada función, para resolver dependencias escritas como referencia.
const nameOfFn = new Map(registrations.filter((r) => r.details.name).map((r) => [r.fn, r.details.name]));
const depName = (d) => (typeof d === 'string' ? d : d?.$id ? nameOfFn.get(d.$id) : undefined);
let unresolved = 0;

const out = [];
let skipped = 0;
for (const { fn, details } of registrations) {
  const source = functions.get(fn);
  if (!source || !details.name) { skipped++; continue; }
  if (details.world === 'ISOLATED') { skipped++; continue; }
  const isFn = details.name.endsWith('.fn');
  out.push({
    name: details.name,
    aliases: (details.aliases || []).filter(Boolean),
    kind: { mime: isFn ? 'fn/javascript' : 'application/javascript' },
    content: Buffer.from(source).toString('base64'),
    dependencies: (details.dependencies || []).map((d) => depName(d) ?? (unresolved++, null)).filter(Boolean),
    ...(details.requiresTrust ? { permission: 1 } : {}),
  });
}

// 2) Recursos de redirección (web_accessible_resources + redirect-resources.js)
const mimeOf = (f) => ({
  '.js': 'application/javascript', '.json': 'application/json', '.html': 'text/html', '.css': 'text/css',
  '.txt': 'text/plain', '.xml': 'text/xml', '.gif': 'image/gif', '.png': 'image/png', '.mp3': 'audio/mp3', '.mp4': 'video/mp4',
}[path.extname(f)] || null);
const redirSrc = fs.readFileSync(path.join(uboDir, 'src/js/redirect-resources.js'), 'utf8');
let mapNode = null;
walk(parse(redirSrc), (n) => { if (n.type === 'NewExpression' && n.callee.name === 'Map') mapNode = n; });
const war = path.join(uboDir, 'src/web_accessible_resources');
let redirects = 0;
for (const entry of mapNode.arguments[0].elements) {
  const [name, props] = entry.elements.map(literal);
  const file = path.join(war, name);
  const mime = mimeOf(name);
  if (!mime || !fs.existsSync(file)) continue;
  const alias = props?.alias ? [].concat(props.alias) : [];
  if (out.some((r) => r.name === name)) continue;
  out.push({ name, aliases: alias, kind: { mime }, content: fs.readFileSync(file).toString('base64') });
  redirects++;
}

// 3) Recursos propios de Brave (tienen prioridad: mismos nombres se sustituyen).
const brave = JSON.parse(fs.readFileSync(braveJson, 'utf8'));
const byName = new Map(out.map((r) => [r.name, r]));
for (const r of brave) byName.set(r.name, r);
const all = [...byName.values()];
fs.writeFileSync(outJson, JSON.stringify(all));
console.log(`scriptlets uBO: ${registrations.length - skipped} (omitidos ${skipped}, deps sin resolver ${unresolved}),redirecciones: ${redirects}, Brave: ${brave.length}, total: ${all.length}, ${(fs.statSync(outJson).size / 1024) | 0} KB`);
