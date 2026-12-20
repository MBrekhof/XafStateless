// The workflow designer's canvas (CARD-3656): draws a CanvasGraph and reports gestures. Imported as a module by Canvas.razor.
// The server owns the data: a gesture previews here, is reported once when it ends, and the next render shows what came of it.
// All texts go in through textContent, never as markup.
const W = 180, H = 60;                  // a node's size, as in Canvas.razor's styles
const NS = "http://www.w3.org/2000/svg";

function svg(name, attributes, parent) {
    const e = document.createElementNS(NS, name);
    for (const [k, v] of Object.entries(attributes)) e.setAttribute(k, v);
    parent.append(e);
    return e;
}

function div(className, parent, text) {
    const e = document.createElement("div");
    e.className = className;
    if (text !== undefined) e.textContent = text;
    parent.append(e);
    return e;
}

/// The curve of the i-th of n parallel arrows from a to b, as its four Bezier points.
export function route(a, b, i, n) {
    const shift = (i - (n - 1) / 2) * 22;
    if (a === b) {                                         // back to itself: a loop above the node
        const rise = 60 + i * 30, half = 24 + i * 8;
        return [[a.x + W / 2 - half, a.y], [a.x + W / 2 - half, a.y - rise], [a.x + W / 2 + half, a.y - rise], [a.x + W / 2 + half, a.y]];
    }
    if (b.x - a.x >= W + 30) {                             // forward: right side to left side
        const bend = (b.x - a.x - W) / 2, spread = shift / 2.5, y1 = a.y + H / 2 + spread, y2 = b.y + H / 2 + spread;
        return [[a.x + W, y1], [a.x + W + bend, y1 + shift * 2], [b.x - bend, y2 + shift * 2], [b.x, y2]];
    }
    if (Math.abs(b.y - a.y) > H + 20) {                    // above or below: the sides that face each other
        const down = b.y > a.y, x1 = a.x + W / 2 + shift + (down ? 12 : -12), x2 = b.x + W / 2 + shift + (down ? 12 : -12);
        const y1 = down ? a.y + H : a.y, y2 = down ? b.y : b.y + H, bend = (y2 - y1) / 2;
        return [[x1, y1], [x1 + shift, y1 + bend], [x2 + shift, y2 - bend], [x2, y2]];
    }
    const depth = Math.max(a.y, b.y) + H + 60 + i * 34;    // back along the same row: underneath
    return [[a.x + W / 2 - 12, a.y + H], [a.x + W / 2 - 12, depth], [b.x + W / 2 + 12, depth], [b.x + W / 2 + 12, b.y + H]];
}

const path = p => `M${p[0]} C${p[1]} ${p[2]} ${p[3]}`;
const middle = p => [0, 1].map(k => (p[0][k] + 3 * p[1][k] + 3 * p[2][k] + p[3][k]) / 8);

export function create(root, dotnet) {
    let graph = { nodes: [], edges: [], readOnly: true }, selected = null;
    let view = { x: 0, y: 0, k: 1 }, fitted = false;
    let redrawing = false, gesture = null, pending = null;                    // a render that arrives during a gesture waits for its end
    const marker = "canvas-arrow-" + Math.random().toString(36).slice(2);

    root.tabIndex = -1;
    const layer = div("layer", root);
    const lines = svg("svg", {}, layer);
    const nodes = div("nodes", layer);
    const handles = svg("svg", {}, layer);                 // above the nodes: an arrow ends on a node's edge

    const nodeOf = id => graph.nodes.find(n => n.id === id);
    const report = (method, ...args) => dotnet.invokeMethodAsync(method, ...args).catch(e => console.error("canvas: " + method, e));

    function place() {
        layer.style.transform = `translate(${view.x}px, ${view.y}px) scale(${view.k})`;
        root.style.backgroundPosition = `${view.x}px ${view.y}px`;
    }

    function fit() {
        const box = root.getBoundingClientRect();
        if (!box.width || !graph.nodes.length) return;     // hidden, or nothing to show yet
        fitted = true;
        const xs = graph.nodes.map(n => n.x), ys = graph.nodes.map(n => n.y);
        const left = Math.min(...xs) - 30, top = Math.min(...ys) - 70, width = Math.max(...xs) + W + 30 - left, height = Math.max(...ys) + H + 90 - top;
        const k = Math.max(0.05, Math.min(1, box.width / width, box.height / height));
        view = { k, x: (box.width - width * k) / 2 - left * k, y: (box.height - height * k) / 2 - top * k };
        place();
    }

    /// Scales around a point of the canvas (its middle by default).
    function zoom(factor, cx, cy) {
        const box = root.getBoundingClientRect();
        cx ??= box.width / 2; cy ??= box.height / 2;
        const k = Math.min(3, Math.max(Math.min(0.1, view.k), view.k * factor));
        view = { k, x: cx - (cx - view.x) * k / view.k, y: cy - (cy - view.y) * k / view.k };
        place();
    }

    /// The pointer's place in the drawing.
    function point(e) {
        const box = root.getBoundingClientRect();
        return { x: (e.clientX - box.left - view.x) / view.k, y: (e.clientY - box.top - view.y) / view.k };
    }

    /// Where a new node goes: right of the selected one, else in the middle of what is visible; below what is already there.
    function freeSpot() {
        const box = root.getBoundingClientRect(), from = nodeOf(selected);
        const x = Math.round(from ? from.x + 260 : (box.width / 2 - view.x) / view.k - W / 2);
        let y = Math.round(from ? from.y : (box.height / 2 - view.y) / view.k - H / 2);
        const taken = () => graph.nodes.some(n => Math.abs(n.x - x) < W + 20 && Math.abs(n.y - y) < H + 20);
        while (taken()) y += 120;
        return [x, y];
    }

    function drawEdges() {
        lines.replaceChildren();
        handles.replaceChildren();
        const defs = svg("defs", {}, lines);
        const arrow = svg("marker", { id: marker, viewBox: "0 0 10 10", refX: 9, refY: 5, markerWidth: 9, markerHeight: 9, markerUnits: "userSpaceOnUse", orient: "auto-start-reverse" }, defs);
        svg("path", { d: "M0 0 L10 5 L0 10 z", fill: "context-stroke" }, arrow);
        const groups = new Map();
        for (const e of graph.edges) {
            const key = e.from + " " + e.to;
            groups.set(key, [...(groups.get(key) ?? []), e]);
        }
        for (const e of graph.edges) {
            const same = groups.get(e.from + " " + e.to), a = nodeOf(e.from), b = nodeOf(e.to);
            const p = route(a, b, same.indexOf(e), same.length), [x, y] = middle(p);
            const g = svg("g", { class: "edge" + (e.id === selected ? " selected" : ""), "data-id": e.id, tabindex: 0, role: "button",
                "aria-label": `Action ${e.label}: ${a.caption} to ${b.caption}`, "aria-pressed": e.id === selected }, lines);
            svg("path", { class: "hit", d: path(p) }, g);
            svg("path", { class: "line", d: path(p), "marker-end": `url(#${marker})` }, g);
            svg("text", { x, y: y + 4 }, g).textContent = e.label;
            if (e.id === selected && !graph.readOnly) svg("circle", { class: "end", cx: p[3][0], cy: p[3][1], r: 7, "data-end": e.id }, handles);
        }
    }

    function draw() {
        const focused = root.contains(document.activeElement) ? document.activeElement.dataset?.id : null;
        drawEdges();
        nodes.replaceChildren();
        for (const n of graph.nodes) {
            const e = div("node" + (n.id === selected ? " selected" : "") + (n.problem ? " problem" : ""), nodes);
            e.dataset.id = n.id;
            e.tabIndex = 0;
            e.setAttribute("role", "button");
            e.setAttribute("aria-pressed", n.id === selected);
            e.setAttribute("aria-label", `Step ${n.caption}, ${n.kind}${n.initial ? ", initial step" : ""}${n.problem ? ", problem: " + n.problem : ""}`);
            e.title = n.problem ?? n.caption;
            Object.assign(e.style, { left: n.x + "px", top: n.y + "px", background: n.fill, borderColor: n.stroke, color: n.color });
            div("caption", e, n.caption);
            div("kind", e, (n.initial ? "▶ " : "") + n.kind);
            if (!graph.readOnly) div("port", e).title = "Drag to another step to connect";
        }
        if (focused) {                                     // the same element, redrawn: not a selection by the user
            redrawing = true;
            root.querySelector(`[data-id="${CSS.escape(focused)}"]`)?.focus({ preventScroll: true });
            redrawing = false;
        }
    }

    function render(next, select) {
        if (gesture) { pending = [next, select]; return; }
        graph = next;
        selected = select;
        draw();
        if (!fitted) fit();
    }

    function select(id) {
        if (selected === id) return;
        selected = id;
        draw();
        report("OnSelect", id);
    }

    // ---- pointer ----

    function nodeAt(e) {
        const id = document.elementFromPoint(e.clientX, e.clientY)?.closest?.(".node")?.dataset.id;
        return root.contains(document.elementFromPoint(e.clientX, e.clientY)) ? nodeOf(id) : undefined;
    }

    function down(e) {
        if (e.button !== 0 || gesture) return;
        const end = e.target.dataset?.end, port = e.target.classList.contains("port");
        const id = e.target.closest?.(".node, .edge")?.dataset.id ?? null;
        const at = point(e), node = nodeOf(id);
        root.setPointerCapture(e.pointerId);
        e.preventDefault();                                // focus is set below: the press may redraw its target
        const base = { pointer: e.pointerId, sx: e.clientX, sy: e.clientY, moved: false };
        if (end) gesture = { ...base, kind: "reconnect", id: end, from: nodeOf(graph.edges.find(x => x.id === end).from) };
        else if (port) gesture = { ...base, kind: "connect", id, from: node };
        else {
            select(id);
            (id ? root.querySelector(`[data-id="${CSS.escape(id)}"]`) : root).focus({ preventScroll: true });   // a form field left this way posts its value
            if (node && !graph.readOnly) gesture = { ...base, kind: "move", id, dx: at.x - node.x, dy: at.y - node.y };
            else if (!id) gesture = { ...base, kind: "pan", view: { ...view } };
        }
    }

    function move(e) {
        if (!gesture || e.pointerId !== gesture.pointer) return;
        if (!gesture.moved && Math.hypot(e.clientX - gesture.sx, e.clientY - gesture.sy) < 5) return;   // a click, so far
        gesture.moved = true;
        root.classList.add("dragging");
        const at = point(e);
        if (gesture.kind === "pan") {
            view = { ...view, x: gesture.view.x + e.clientX - gesture.sx, y: gesture.view.y + e.clientY - gesture.sy };
            place();
        } else if (gesture.kind === "move") {
            const n = nodeOf(gesture.id), element = nodes.querySelector(`[data-id="${CSS.escape(n.id)}"]`);
            n.x = Math.round(at.x - gesture.dx); n.y = Math.round(at.y - gesture.dy);
            element.style.left = n.x + "px"; element.style.top = n.y + "px";
            drawEdges();
        } else {
            const target = nodeAt(e);
            for (const x of nodes.children) x.classList.toggle("target", x.dataset.id === target?.id);
            gesture.line ??= svg("path", { fill: "none", stroke: "currentColor", "stroke-width": 1.8, "stroke-dasharray": "6 4", "marker-end": `url(#${marker})` }, lines);
            gesture.line.setAttribute("d", `M${gesture.from.x + W} ${gesture.from.y + H / 2} L${at.x} ${at.y}`);
        }
    }

    function up(e) {
        if (!gesture || e.pointerId !== gesture.pointer) return;
        const done = gesture, cancelled = e.type === "pointercancel", target = cancelled ? undefined : nodeAt(e);
        gesture = null;
        root.classList.remove("dragging");
        const edit = !cancelled && done.moved && done.kind !== "pan";
        if (done.kind === "move" && done.moved) {          // reported even when cancelled: the node stands there on screen
            const n = nodeOf(done.id);
            report("OnMove", n.id, n.x, n.y);
        } else if (edit && target) {
            if (done.kind === "connect") report("OnConnect", done.id, target.id);
            else report("OnReconnect", done.id, target.id);
        }
        if (pending) { const p = pending; pending = null; render(...p); } else if (done.kind !== "pan" && done.kind !== "move") draw();
    }

    function wheel(e) {
        if (!e.ctrlKey) return;                            // a plain wheel scrolls the page
        e.preventDefault();
        const box = root.getBoundingClientRect();
        zoom(Math.exp(-e.deltaY / 400), e.clientX - box.left, e.clientY - box.top);
    }

    // The click of a double-click redraws the node, so the second one may hit a new element: ask for what is under the pointer.
    function open(e) {
        const id = document.elementFromPoint(e.clientX, e.clientY)?.closest?.(".node, .edge")?.dataset.id;
        if (id && root.contains(e.target)) report("OnOpen", id);
    }

    // ---- keyboard: Tab walks the steps and actions, Enter opens, Delete removes, the arrows move a step ----

    const arrows = { ArrowLeft: [-20, 0], ArrowRight: [20, 0], ArrowUp: [0, -20], ArrowDown: [0, 20] };
    let nudged = null;

    function key(e) {
        const id = e.target.closest?.(".node, .edge")?.dataset.id;
        if (!id || gesture) return;
        if (e.key === "Enter") report("OnOpen", id);
        else if (e.key === " ") select(id);
        else if (e.key === "Delete" && !graph.readOnly) report("OnDelete", id);
        else if (arrows[e.key] && nodeOf(id) && !graph.readOnly) {
            const n = nodeOf(id);
            n.x += arrows[e.key][0]; n.y += arrows[e.key][1];
            nudged = id;
            draw();
        } else return;
        e.preventDefault();
    }

    function keyDone() {                                   // one report per run of arrow presses
        const n = nudged && nodeOf(nudged);
        nudged = null;
        if (n) report("OnMove", n.id, n.x, n.y);
    }

    function focus(e) {
        const id = e.target.closest?.(".node, .edge")?.dataset.id;
        if (id && !gesture && !redrawing) select(id);
    }

    root.addEventListener("pointerdown", down);
    root.addEventListener("pointermove", move);
    root.addEventListener("pointerup", up);
    root.addEventListener("pointercancel", up);
    root.addEventListener("wheel", wheel, { passive: false });
    root.addEventListener("dblclick", open);
    root.addEventListener("keydown", key);
    root.addEventListener("keyup", keyDone);
    root.addEventListener("focusin", focus);
    const resized = new ResizeObserver(() => { if (!fitted) fit(); });   // drawn while its tab was hidden
    resized.observe(root);
    place();

    return { render, fit, zoom, freeSpot, dispose: () => { resized.disconnect(); root.replaceChildren(); } };
}
