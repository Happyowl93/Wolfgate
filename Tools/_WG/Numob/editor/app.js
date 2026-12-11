// The numob behaviour editor page. model.js holds the rules; this file draws the tree and applies edits.
import * as m from "./model.js";

const T = m.TYPE;
const $ = (id) => document.getElementById(id);

let state = null;
let history = [];
let dirty = new Set();
let removed = new Map();
let familiesDirty = new Set();
const ui = { selected: null, family: "", filter: "", open: new Set(), flash: null };

// ---------- DOM helpers ----------

function h(tag, props, ...children) {
  const el = document.createElement(tag);
  for (const [key, value] of Object.entries(props || {})) {
    if (value === false || value == null) continue;
    if (key === "class") el.className = value;
    else if (key.startsWith("on")) el.addEventListener(key.slice(2), value);
    else if (key === "value") el.value = value;
    else if (key === "checked") el.checked = value;
    else el.setAttribute(key, value === true ? "" : value);
  }
  for (const child of children.flat(Infinity)) {
    if (child == null || child === false) continue;
    el.append(child.nodeType ? child : String(child));
  }
  return el;
}

function button(label, onclick, props = {}) {
  return h("button", { class: "small", onclick, ...props }, label);
}

function setStatus(text) {
  $("status").textContent = text;
}

// ---------- state and edits ----------

function snapshot() {
  return JSON.stringify({
    compounds: [...state.compounds.values()],
    roots: [...state.families.values()].map((f) => [f.id, f.root]),
    dirty: [...dirty],
    removed: [...removed],
    familiesDirty: [...familiesDirty],
  });
}

function restore(text) {
  const saved = JSON.parse(text);
  state.compounds = new Map(saved.compounds.map((c) => [c.id, c]));
  for (const [id, root] of saved.roots) state.families.get(id).root = root;
  dirty = new Set(saved.dirty);
  removed = new Map(saved.removed);
  familiesDirty = new Set(saved.familiesDirty);
}

/** Applies an edit to a compound, keeping an undo step. */
function edit(id, fn) {
  history.push(snapshot());
  if (history.length > 100) history.shift();
  fn();
  if (id) dirty.add(id);
  render();
}

function undo() {
  if (!history.length) return;
  restore(history.pop());
  render();
}

function changeCount() {
  return dirty.size + removed.size + familiesDirty.size;
}

function changes() {
  const compounds = [...dirty].filter((id) => state.compounds.has(id)).map((id) => {
    const compound = state.compounds.get(id);
    return { id, file: compound.file, data: compound.data, comment: compound.isNew ? compound.comment : undefined };
  });
  for (const [id, file] of removed) compounds.push({ id, file, remove: true });
  const families = [...familiesDirty].map((id) => ({ id, root: state.families.get(id).root }));
  return { compounds, families };
}

async function load() {
  const response = await fetch("/api/data");
  const data = await response.json();
  state = m.buildState(data.schema, data.docs, data.files);
  history = [];
  dirty = new Set();
  removed = new Map();
  familiesDirty = new Set();
  if (!ui.selected || !exists(ui.selected)) ui.selected = { kind: "compound", id: state.schema.defaultRoot };
  render();
}

function exists(selected) {
  return selected.kind === "family" ? state.families.has(selected.id) : state.compounds.has(selected.id);
}

async function post(path, body) {
  const response = await fetch(path, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });
  if (!response.ok) {
    const error = await response.json().catch(() => ({ error: response.statusText }));
    throw new Error(error.error);
  }
  return response;
}

async function save() {
  if (!changeCount()) return setStatus("Nothing to save.");
  const errors = m.validate(state).filter((p) => p.level === "error").length;
  if (errors && !confirm(`The tree has ${errors} error(s). Save anyway?`)) return;
  try {
    const response = await post("/api/save", changes());
    const data = await response.json();
    state = m.buildState(state.schema, state.docs, data.files);
    history = [];
    dirty = new Set();
    removed = new Map();
    familiesDirty = new Set();
    setStatus("Saved.");
    render();
  } catch (error) {
    alert(`Save failed: ${error.message}`);
  }
}

async function upload() {
  if (!changeCount()) return setStatus("Nothing changed to upload.");
  try {
    const text = await (await post("/api/upload", changes())).text();
    const link = h("a", { href: URL.createObjectURL(new Blob([text], { type: "text/yaml" })), download: "numob_upload.yml" });
    link.click();
    modal("Upload to a dev server", (close) => [
      h("p", null, "Saved numob_upload.yml. On a running dev server, as an admin, run ", h("code", null, "loadprototype"),
        " and pick it. Every HTN mob replans at once, and mobs of a family whose root changed move onto it."),
      h("pre", null, text),
      h("div", { class: "actions" }, h("button", { onclick: close }, "Close")),
    ]);
  } catch (error) {
    alert(`Upload YAML failed: ${error.message}`);
  }
}

// ---------- dialogs ----------

function modal(title, build) {
  const dialog = h("dialog");
  const close = () => {
    dialog.close();
    dialog.remove();
  };
  dialog.append(h("h2", null, title), ...build(close));
  dialog.addEventListener("cancel", close);
  document.body.append(dialog);
  dialog.showModal();
  return dialog;
}

/** Lets the user pick one of the items: { id, label, detail, chips, lacks }. */
function pick(title, items, onPick) {
  modal(title, (close) => {
    const list = h("div", { class: "list" });
    const search = h("input", { type: "search", placeholder: "Filter", style: "width:100%" });
    const draw = () => {
      const words = search.value.toLowerCase().split(/\s+/).filter(Boolean);
      const shown = items.filter((i) => words.every((w) => `${i.label} ${i.detail || ""}`.toLowerCase().includes(w)));
      list.replaceChildren(...shown.slice(0, 200).map((item) => h("button", {
        class: `item${item.lacks ? " lacks" : ""}`,
        onclick: () => { close(); onPick(item.id); },
      }, h("b", null, item.label), " ", (item.chips || []).map((c) => chip(c)), item.detail ? h("small", null, item.detail) : null)));
    };
    search.addEventListener("input", draw);
    search.addEventListener("keydown", (e) => {
      if (e.key === "Enter") list.querySelector("button")?.click();
    });
    draw();
    setTimeout(() => search.focus());
    return [search, list, h("div", { class: "actions" }, h("button", { onclick: close }, "Cancel"))];
  });
}

function pickNode(kind, onPick) {
  const components = familyComponentsOrNull();
  const items = Object.entries(state.schema.nodes)
    .filter(([, spec]) => spec.kind === kind)
    .sort(([a, x], [b, y]) => (y.numob - x.numob) || a.localeCompare(b))
    .map(([name, spec]) => ({
      id: name,
      label: name,
      detail: summary(name),
      chips: (spec.requires || []).map((c) => [c, components && !components.has(c)]),
      lacks: components && m.missing(spec.requires, components),
    }));
  pick(kind === "operator" ? "Add an action" : "Add a condition", items, onPick);
}

function pickCompound(onPick) {
  const own = [...state.compounds.keys()];
  const items = own.map((id) => ({ id, label: id, detail: state.compounds.get(id).comment.replace(/^#\s*/gm, "") }))
    .concat(state.schema.compounds.filter((id) => !state.compounds.has(id)).map((id) => ({ id, label: id, detail: "upstream" })));
  pick("Run a subtree", items, onPick);
}

function newCompound(prefill) {
  modal("New compound", (close) => {
    const id = h("input", { type: "text", value: prefill?.id || "WGNumob", required: true });
    const file = h("select", null, state.files.map((f) => h("option", { value: f }, f)));
    file.value = prefill?.file || "numob.yml";
    const comment = h("input", { type: "text", value: prefill?.comment || "", placeholder: "One line on what it does" });
    const create = () => {
      const name = id.value.trim();
      if (!/^[A-Za-z][A-Za-z0-9]*$/.test(name)) return alert("Use letters and digits only.");
      if (state.compounds.has(name) || state.schema.compounds.includes(name)) return alert(`${name} already exists.`);
      close();
      edit(name, () => {
        const data = prefill?.data ? { ...prefill.data, id: name } : { type: "htnCompound", id: name, branches: [{ tasks: [] }] };
        state.compounds.set(name, { id: name, file: file.value, data, comment: comment.value.trim(), isNew: true });
        removed.delete(name);
        prefill?.after?.(name);
        ui.selected = { kind: "compound", id: name };
      });
    };
    return [
      h("form", { onsubmit: (e) => { e.preventDefault(); create(); } },
        h("label", null, "ID"), id, h("label", null, "File"), file, h("label", null, "Comment"), comment),
      h("div", { class: "actions" }, h("button", { onclick: close }, "Cancel"), h("button", { class: "primary", onclick: create }, "Create")),
    ];
  });
}

// ---------- shared bits ----------

function familyComponentsOrNull() {
  return ui.family ? m.familyComponents(state, ui.family) : null;
}

function summary(type) {
  return state.docs[type]?.summary || "";
}

function chip(entry) {
  const [name, lacking] = Array.isArray(entry) ? entry : [entry, false];
  return h("span", { class: `chip${lacking ? " missing" : ""}`, title: lacking ? `${ui.family} lacks ${name}` : "needs" }, name);
}

function select(kind, id) {
  ui.selected = { kind, id };
  render();
  $("main").scrollTop = 0;
}

function describe(task) {
  if (task[T] === "HTNCompoundTask") return `[${task.task}]`;
  return (task.operator?.[T] || "?").replace(/Operator$/, "");
}

function describeBranch(branch) {
  const when = (branch.preconditions || []).map((p) => `${p.invert ? "not " : ""}${p[T].replace(/Precondition$/, "")}`);
  return `${when.length ? `if ${when.join(", ")} ` : "always "}→ ${(branch.tasks || []).map(describe).join(", ")}`;
}

// ---------- node editing ----------

function fieldInput(spec, field, node, onSet) {
  const value = field.name in node ? node[field.name] : field.default;
  const set = (v) => onSet(field.name, v);
  switch (field.type) {
    case "bool":
      return h("input", { type: "checkbox", checked: !!value, onchange: (e) => set(e.target.checked) });
    case "int":
    case "float":
    case "timespan":
      return h("input", {
        type: "number", step: "any", value: value ?? "", title: field.type === "timespan" ? "seconds" : null,
        onchange: (e) => {
          if (e.target.value === "") return set(field.nullable ? null : 0);
          const number = Number(e.target.value);
          set(field.type === "int" ? Math.round(number) : number);
        },
      });
    case "enum":
      return h("select", { onchange: (e) => set(e.target.value === "null" ? null : e.target.value) },
        field.nullable ? h("option", { value: "null" }, "(none)") : null,
        field.values.map((v) => h("option", { value: v, selected: v === value }, v)));
    case "list":
      if (field.item === "enum") {
        const chosen = new Set(value || []);
        return h("div", { class: "toggles" }, field.values.map((v) => h("button", {
          class: chosen.has(v) ? "on" : "",
          onclick: () => set(field.values.filter((x) => (x === v ? !chosen.has(v) : chosen.has(x)))),
        }, v)));
      }
      return h("input", {
        type: "text", value: (value || []).join(", "), placeholder: `${field.item}, ${field.item}, …`,
        onchange: (e) => {
          const parts = e.target.value.split(",").map((s) => s.trim()).filter(Boolean);
          set(field.item === "int" || field.item === "float" ? parts.map(Number) : parts);
        },
      });
    case "string":
      return h("input", { type: "text", value: value ?? "", list: /key$/i.test(field.name) ? "keys" : null, onchange: (e) => set(e.target.value) });
    default:
      return h("textarea", {
        value: value === undefined ? "" : JSON.stringify(value, null, 1),
        placeholder: `${field.clr} as JSON`,
        onchange: (e) => {
          try {
            set(e.target.value.trim() ? JSON.parse(e.target.value) : undefined);
          } catch {
            e.target.classList.add("bad");
          }
        },
      });
  }
}

/** One operator or precondition with its fields. */
function nodeView(compoundId, node, { onRemove, onRetype, kind }) {
  const spec = state.schema.nodes[node[T]];
  const components = familyComponentsOrNull();
  const needs = m.nodeNeeds(state.schema, node) || [];
  const lacks = components && m.missing(needs, components);
  const change = (fn) => edit(compoundId, fn);
  const head = h("div", { class: "head" },
    h("button", { class: "type", title: `${summary(node[T])}\nClick to change the type.`, onclick: () => pickNode(kind, (t) => change(() => onRetype(t))) }, node[T]),
    needs.map((c) => chip([c, components && !components.has(c)])),
    h("span", { class: "doc" }, spec ? summary(node[T]) : "Unknown node type"),
    onRemove ? button("✕", () => change(onRemove), { title: "Remove" }) : null);

  const fields = h("div", { class: "fields" });
  if (spec) {
    const docs = state.docs[node[T]]?.fields || {};
    for (const field of spec.fields) {
      if (!(field.name in node) && !field.required) continue;
      fields.append(
        h("label", { title: docs[field.member] || "" }, field.name),
        fieldInput(spec, field, node, (name, value) => change(() => {
          if (value === undefined) delete node[name];
          else node[name] = value;
        })),
        field.required ? h("span") : button("✕", () => change(() => delete node[field.name]), { title: "Back to the default" }));
    }
    const unset = spec.fields.filter((f) => !(f.name in node));
    if (unset.length) {
      fields.append(h("span"), h("select", {
        class: "adder",
        onchange: (e) => {
          const field = unset.find((f) => f.name === e.target.value);
          change(() => { node[field.name] = field.default ?? (field.type === "list" ? [] : field.type === "other" ? {} : ""); });
        },
      }, h("option", { value: "" }, "+ field"), unset.map((f) => h("option", { value: f.name, title: docs[f.member] || "" }, f.name))), h("span"));
    }
  } else {
    for (const [name, value] of Object.entries(node)) {
      if (name !== T) fields.append(h("label", null, name), h("code", null, JSON.stringify(value)), h("span"));
    }
  }
  return h("div", { class: `node${lacks ? " lacks" : ""}`, title: lacks ? `${ui.family} lacks ${lacks}` : null }, head, fields);
}

function listTools(compoundId, list, index) {
  const move = (to) => edit(compoundId, () => list.splice(to, 0, list.splice(index, 1)[0]));
  return [
    button("↑", () => move(index - 1), { disabled: index === 0, title: "Move up" }),
    button("↓", () => move(index + 1), { disabled: index === list.length - 1, title: "Move down" }),
    button("✕", () => edit(compoundId, () => list.splice(index, 1)), { title: "Remove" }),
  ];
}

function conditionList(compoundId, owner, label) {
  return [
    (owner.preconditions || []).map((condition, i) => nodeView(compoundId, condition, {
      kind: "precondition",
      onRemove: () => {
        owner.preconditions.splice(i, 1);
        if (!owner.preconditions.length) delete owner.preconditions;
      },
      onRetype: (t) => { owner.preconditions[i] = m.newNode(state.schema, t); },
    })),
    h("div", { class: "adders" }, button(label, () => pickNode("precondition", (t) => edit(compoundId, () => {
      owner.preconditions ||= [];
      owner.preconditions.push(m.newNode(state.schema, t));
    })))),
  ];
}

function outline(id, depth) {
  const compound = state.compounds.get(id);
  if (!compound) return h("div", { class: "outline" }, "Upstream compound; not edited here.");
  return h("ol", { class: "outline", start: 0 }, (compound.data.branches || []).map((branch) => h("li", null, describeBranch(branch),
    depth < 2 ? (branch.tasks || []).filter((t) => t[T] === "HTNCompoundTask" && ui.open.has(`${id}>${t.task}`)).map((t) => outline(t.task, depth + 1)) : null)));
}

function taskView(compoundId, tasks, index) {
  const task = tasks[index];
  const tools = h("span", { class: "tools" }, listTools(compoundId, tasks, index));
  if (task[T] === "HTNCompoundTask") {
    const key = `${compoundId}>${task.task}`;
    const open = ui.open.has(key);
    return h("div", { class: "task sub" },
      h("div", { class: "head" },
        button(open ? "▾" : "▸", () => { open ? ui.open.delete(key) : ui.open.add(key); render(); }, { title: "Show its branches" }),
        h("button", { class: "link", onclick: () => select("compound", task.task) }, task.task),
        h("span", { class: "doc" }, (state.compounds.get(task.task)?.comment || "").replace(/^#\s*/gm, "")),
        button("change", () => pickCompound((id) => edit(compoundId, () => { task.task = id; })), { title: "Run another subtree" }),
        tools),
      open ? outline(task.task, 0) : null);
  }

  const extra = state.schema.primitiveTask.filter((f) => f.name in task);
  return h("div", { class: "task" },
    h("div", { class: "head" }, h("b", null, `${index + 1}.`), tools),
    task.operator ? nodeView(compoundId, task.operator, { kind: "operator", onRetype: (t) => { task.operator = m.newNode(state.schema, t); } })
      : button("choose action", () => pickNode("operator", (t) => edit(compoundId, () => { task.operator = m.newNode(state.schema, t); }))),
    extra.length ? h("div", { class: "fields" }, extra.map((f) => [h("label", null, f.name),
      fieldInput(null, f, task, (name, value) => edit(compoundId, () => { task[name] = value; })),
      button("✕", () => edit(compoundId, () => delete task[f.name]))])) : null,
    h("div", { class: "only stack" }, conditionList(compoundId, task, "+ only if")));
}

// ---------- views ----------

function compoundView(id) {
  const compound = state.compounds.get(id);
  const branches = compound.data.branches || [];
  const refs = m.references(state, id);
  const components = familyComponentsOrNull();
  const live = new Map();
  const reasons = branches.map((b) => (components ? m.whyDead(state, b, components, live) : null));
  const runnable = reasons.filter((r) => !r).length;

  const view = [
    h("h2", null, id),
    h("div", { class: "meta" },
      `${compound.file}${dirty.has(id) ? " • unsaved" : ""} · used by `,
      refs.compounds.length + refs.families.length === 0 && id !== state.schema.defaultRoot ? "nothing " : null,
      id === state.schema.defaultRoot ? "every family without a root " : null,
      refs.families.map((f) => h("button", { class: "link", onclick: () => select("family", f) }, `${f} (root)`)),
      refs.compounds.map((c) => h("button", { class: "link", onclick: () => select("compound", c) }, c)),
      button("Delete", () => {
        if (!confirm(`Delete ${id}?`)) return;
        edit(null, () => {
          state.compounds.delete(id);
          dirty.delete(id);
          if (!compound.isNew) removed.set(id, compound.file);
          ui.selected = { kind: "compound", id: state.schema.defaultRoot };
        });
      }, { disabled: refs.compounds.length + refs.families.length > 0 || id === state.schema.defaultRoot, title: "Only a compound nothing uses can go" })),
    compound.comment ? h("div", { class: "note" }, compound.comment.replace(/^#\s?/gm, "")) : null,
    components ? h("p", null, `${ui.family} can run ${runnable} of ${branches.length} branches here.`) : null,
  ];

  branches.forEach((branch, i) => {
    const why = reasons[i];
    const tasks = branch.tasks || [];
    view.push(h("section", { class: `branch${components ? (why ? " dead" : " live") : ""}${ui.flash === i ? " flash" : ""}`, id: `b-${i}` },
      h("div", { class: "bar" },
        h("b", null, `Branch ${i}`),
        components ? h("span", { class: why ? "why" : "ok" }, why ? `never runs: ${why}` : "can run") : null,
        h("span", { class: "tools" },
          button("⧉", () => edit(id, () => branches.splice(i + 1, 0, structuredClone(branch))), { title: "Duplicate" }),
          listTools(id, branches, i))),
      h("div", { class: "part" }, h("label", null, "When"), h("div", { class: "stack" }, conditionList(id, branch, "+ condition"))),
      h("div", { class: "part" }, h("label", null, "Do"), h("div", { class: "stack" },
        tasks.map((_, t) => taskView(id, tasks, t)),
        h("div", { class: "adders" },
          button("+ action", () => pickNode("operator", (type) => edit(id, () => (branch.tasks ||= []).push({ [T]: "HTNPrimitiveTask", operator: m.newNode(state.schema, type) })))),
          button("+ subtree", () => pickCompound((sub) => edit(id, () => (branch.tasks ||= []).push({ [T]: "HTNCompoundTask", task: sub })))))))));
  });

  view.push(h("div", { class: "adders" }, button("+ branch", () => edit(id, () => (compound.data.branches ||= []).push({ tasks: [] })))));
  return view;
}

function familyView(id) {
  const family = state.families.get(id);
  const components = m.familyComponents(state, id);
  const root = family.root || state.schema.defaultRoot;
  const live = new Map();
  const branches = state.compounds.get(root)?.data.branches || [];
  const setRoot = (value) => edit(null, () => {
    family.root = value || null;
    familiesDirty.add(id);
  });

  return [
    h("h2", null, id),
    h("div", { class: "meta" }, `${family.file}${familiesDirty.has(id) ? " • unsaved" : ""}`),
    family.data.desc ? h("p", null, family.data.desc) : null,
    h("h3", null, "Traits"), h("p", null, (family.data.traits || []).join(", ") || "none"),
    h("h3", null, "Components its traits give"), h("p", null, [...components].sort().map((c) => chip(c))),
    h("h3", null, "Root task"),
    h("p", null,
      h("select", { onchange: (e) => setRoot(e.target.value) },
        h("option", { value: "" }, `default (${state.schema.defaultRoot})`),
        [...state.compounds.keys()].sort().map((c) => h("option", { value: c, selected: c === family.root }, c))),
      " ", h("button", { class: "link", onclick: () => select("compound", root) }, "open"),
      " ", button("New root from the default", () => newCompound({
        id: `WGNumob${id}Compound`,
        file: "family_roots.yml",
        comment: `${id}: the default root's branches its traits can run.`,
        data: m.rootFor(state, id, ""),
        after: (name) => { family.root = name; familiesDirty.add(id); },
      }), { title: "Copies the default root, keeping only the branches this family can run" })),
    h("h3", null, `Branches of ${root}`),
    h("ol", { start: 0 }, branches.map((b) => {
      const why = m.whyDead(state, b, components, live);
      return h("li", { class: why ? "why" : "" }, describeBranch(b), why ? h("small", null, ` — never runs: ${why}`) : null);
    })),
  ];
}

function sideList() {
  const words = ui.filter.toLowerCase();
  const match = (text) => text.toLowerCase().includes(words);
  const roots = new Set([state.schema.defaultRoot, ...[...state.families.values()].map((f) => f.root).filter(Boolean)]);
  const link = (kind, id, extra) => h("a", {
    href: "#",
    class: [ui.selected?.kind === kind && ui.selected.id === id ? "on" : "", (kind === "family" ? familiesDirty : dirty).has(id) ? "dirty" : ""].join(" "),
    onclick: (e) => { e.preventDefault(); select(kind, id); },
  }, id, extra ? h("small", null, ` ${extra}`) : null);
  const families = [...state.families.values()].filter((f) => match(f.id)).sort((a, b) => a.id.localeCompare(b.id));
  const compounds = [...state.compounds.keys()].filter(match).sort();
  return [
    h("h3", null, "Root tasks"), compounds.filter((c) => roots.has(c)).map((c) => link("compound", c)),
    h("h3", null, "Subtrees"), compounds.filter((c) => !roots.has(c)).map((c) => link("compound", c)),
    h("h3", null, "Families"), families.map((f) => link("family", f.id, f.root ? "own root" : "")),
  ];
}

function problemsView() {
  const problems = m.validate(state);
  const errors = problems.filter((p) => p.level === "error").length;
  return [
    h("h3", null, problems.length ? `${errors} error(s), ${problems.length - errors} warning(s)` : "No problems"),
    problems.map((p) => h("button", {
      class: `problem ${p.level}`,
      onclick: () => {
        if (p.compound) {
          ui.flash = p.branch;
          select("compound", p.compound);
          document.getElementById(`b-${p.branch}`)?.scrollIntoView({ block: "center" });
        } else if (p.family) {
          select("family", p.family);
        }
      },
    }, p.message, h("small", null, [p.family, p.compound, p.branch != null ? `branch ${p.branch}` : null].filter(Boolean).join(" · ")))),
  ];
}

function render() {
  if (!state) return;
  if (ui.selected && !exists(ui.selected)) ui.selected = { kind: "compound", id: state.schema.defaultRoot };
  const scroll = $("main").scrollTop;

  const family = $("family");
  family.replaceChildren(h("option", { value: "" }, "(none)"),
    ...[...state.families.keys()].sort().map((f) => h("option", { value: f, selected: f === ui.family }, f)));

  $("keys").replaceChildren(...[...m.knownKeys(state)].sort().map((k) => h("option", { value: k })));
  $("lists").replaceChildren(...sideList().flat(Infinity));
  $("main").replaceChildren(...[ui.selected.kind === "family" ? familyView(ui.selected.id) : compoundView(ui.selected.id)].flat(Infinity).filter(Boolean));
  $("problems").replaceChildren(...problemsView().flat(Infinity));
  $("main").scrollTop = scroll;

  const count = changeCount();
  $("save").textContent = count ? `Save (${count})` : "Save";
  $("save").disabled = !count;
  $("upload").disabled = !count;
  $("undo").disabled = !history.length;
  ui.flash = null;
}

// ---------- wiring ----------

$("family").addEventListener("change", (e) => { ui.family = e.target.value; render(); });
$("filter").addEventListener("input", (e) => { ui.filter = e.target.value; $("lists").replaceChildren(...sideList().flat(Infinity)); });
$("save").addEventListener("click", save);
$("upload").addEventListener("click", upload);
$("undo").addEventListener("click", undo);
$("new").addEventListener("click", () => newCompound());
$("revert").addEventListener("click", () => {
  if (!changeCount() || confirm("Drop every unsaved change?")) load();
});

document.addEventListener("keydown", (e) => {
  if (!(e.ctrlKey || e.metaKey) || document.querySelector("dialog[open]")) return;
  if (e.key === "s") { e.preventDefault(); save(); }
  if (e.key === "z" && !["INPUT", "TEXTAREA"].includes(document.activeElement?.tagName)) { e.preventDefault(); undo(); }
});

window.addEventListener("beforeunload", (e) => {
  if (changeCount()) e.preventDefault();
});

load().catch((error) => {
  $("main").replaceChildren(h("p", { class: "empty" }, `Could not load: ${error.message}`));
});
