(() => {
  const canvas = document.getElementById('graph-canvas');
  const emptyEl = document.getElementById('graph-empty');
  const ctx = canvas.getContext('2d');

  let nodes = [];
  let edges = [];
  let centerId = null;
  let hoveredNode = null;
  let cachedNeighbors = new Set();
  let draggedNode = null;
  let isPanning = false;
  let pointerDownPos = { x: 0, y: 0 };
  let panStart = { x: 0, y: 0 };
  let offset = { x: 0, y: 0 };
  let scale = 1;
  let dragMoved = false;
  let rafId = null;
  let simulationAlpha = 0;

  const DRAG_CLICK_THRESHOLD_SQ = 25; // 5px movement threshold

  function updateHoveredNode(nextNode) {
    if (nextNode === hoveredNode) {
      return false;
    }
    hoveredNode = nextNode;
    cachedNeighbors = new Set();
    if (hoveredNode) {
      cachedNeighbors.add(hoveredNode);
      for (const e of edges) {
        if (e.source === hoveredNode) cachedNeighbors.add(e.target);
        if (e.target === hoveredNode) cachedNeighbors.add(e.source);
      }
    }
    return true;
  }

  function scheduleFrame(wakePhysics = false) {
    if (wakePhysics) {
      simulationAlpha = Math.max(simulationAlpha, 0.55);
    }
    if (document.hidden || rafId !== null) {
      return;
    }
    rafId = requestAnimationFrame(draw);
  }

  let colors = {
    bg: '#ffffff',
    node: '#1d63d6',
    unresolved: '#8b95a5',
    edge: '#cfdceb',
    text: '#182230',
    muted: '#73849b',
    accent: '#1d63d6',
  };

  function postToHost(payload) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage(payload);
    }
  }

  function resize() {
    const dpr = window.devicePixelRatio || 1;
    canvas.width = Math.max(1, canvas.clientWidth * dpr);
    canvas.height = Math.max(1, canvas.clientHeight * dpr);
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    scheduleFrame(false);
  }
  window.addEventListener('resize', resize);
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden && nodes.length > 0) {
      scheduleFrame(false);
    }
  });
  resize();

  function screenToWorld(sx, sy) {
    return {
      x: (sx - canvas.clientWidth / 2 - offset.x) / scale,
      y: (sy - canvas.clientHeight / 2 - offset.y) / scale,
    };
  }

  const MAX_NODES = 700;

  function loadGraph(data, activeCenterId) {
    centerId = activeCenterId || null;
    let rawNodes = data?.nodes || [];
    let rawEdges = data?.edges || [];

    // Cap very large graphs so the force simulation and rendering stay smooth.
    // Keep the highest-degree nodes plus the active center note.
    if (rawNodes.length > MAX_NODES) {
      const ranked = [...rawNodes].sort((a, b) => (b.degree || 0) - (a.degree || 0));
      const keep = new Set(ranked.slice(0, MAX_NODES).map((n) => n.id));
      const centerNode = centerId
        ? rawNodes.find((n) => n.id === centerId)
        : null;
      if (centerNode && !keep.has(centerNode.id)) {
        keep.delete(ranked[MAX_NODES - 1].id);
        keep.add(centerNode.id);
      }
      rawNodes = rawNodes.filter((n) => keep.has(n.id));
      rawEdges = rawEdges.filter((e) => keep.has(e.sourceId) && keep.has(e.targetId));
    }

    const radius = Math.max(80, Math.sqrt(rawNodes.length) * 45);
    nodes = rawNodes.map((n, idx) => {
      const angle = (idx / Math.max(1, rawNodes.length)) * Math.PI * 2;
      const r = n.id === centerId ? 0 : radius * (0.55 + Math.random() * 0.45);
      return {
        ...n,
        x: Math.cos(angle) * r,
        y: Math.sin(angle) * r,
        vx: 0,
        vy: 0,
        radius: Math.min(18, 6 + Math.sqrt(n.degree || 0) * 3.2),
      };
    });

    const nodeById = new Map(nodes.map((n) => [n.id.toLowerCase(), n]));
    edges = rawEdges
      .map((e) => ({
        source: nodeById.get(e.sourceId.toLowerCase()),
        target: nodeById.get(e.targetId.toLowerCase()),
      }))
      .filter((e) => e.source && e.target);

    offset = { x: 0, y: 0 };
    scale = 1;
    updateHoveredNode(null);
    emptyEl.style.display = nodes.length === 0 ? 'flex' : 'none';
    simulationAlpha = nodes.length > 0 ? 1.0 : 0;
    scheduleFrame(false);
  }

  function stepPhysics() {
    const repulsion = 2200;
    const springLength = 95;
    const springStrength = 0.018;
    const gravity = 0.008;
    const damping = 0.86;
    const cellSize = 140;
    const cutoffSq = cellSize * cellSize * 4;

    // Spatial hash keeps repulsion roughly O(n) instead of O(n^2).
    const grid = new Map();
    const cellKey = (cx, cy) => cx + ',' + cy;
    for (let i = 0; i < nodes.length; i++) {
      const n = nodes[i];
      const key = cellKey(Math.floor(n.x / cellSize), Math.floor(n.y / cellSize));
      let bucket = grid.get(key);
      if (!bucket) {
        bucket = [];
        grid.set(key, bucket);
      }
      bucket.push(i);
    }

    for (let i = 0; i < nodes.length; i++) {
      const a = nodes[i];
      const aCx = Math.floor(a.x / cellSize);
      const aCy = Math.floor(a.y / cellSize);
      for (let ox = -1; ox <= 1; ox++) {
        for (let oy = -1; oy <= 1; oy++) {
          const bucket = grid.get(cellKey(aCx + ox, aCy + oy));
          if (!bucket) continue;
          for (const j of bucket) {
            if (j <= i) continue;
            const b = nodes[j];
            const dx = b.x - a.x;
            const dy = b.y - a.y;
            const distSq = dx * dx + dy * dy + 1;
            if (distSq > cutoffSq) continue;
            const force = repulsion / distSq;
            const dist = Math.sqrt(distSq);
            const fx = (dx / dist) * force;
            const fy = (dy / dist) * force;
            a.vx -= fx;
            a.vy -= fy;
            b.vx += fx;
            b.vy += fy;
          }
        }
      }
      a.vx -= a.x * gravity;
      a.vy -= a.y * gravity;
    }

    for (const edge of edges) {
      const dx = edge.target.x - edge.source.x;
      const dy = edge.target.y - edge.source.y;
      const dist = Math.sqrt(dx * dx + dy * dy) || 1;
      const delta = (dist - springLength) * springStrength;
      const fx = (dx / dist) * delta;
      const fy = (dy / dist) * delta;
      edge.source.vx += fx;
      edge.source.vy += fy;
      edge.target.vx -= fx;
      edge.target.vy -= fy;
    }

    let maxSpeedSq = 0;
    for (const n of nodes) {
      if (n === draggedNode) {
        n.vx = 0;
        n.vy = 0;
        continue;
      }
      n.vx *= damping;
      n.vy *= damping;
      n.x += n.vx;
      n.y += n.vy;
      const speedSq = n.vx * n.vx + n.vy * n.vy;
      if (speedSq > maxSpeedSq) {
        maxSpeedSq = speedSq;
      }
    }

    simulationAlpha *= 0.985;
    if (!draggedNode && maxSpeedSq < 0.0025) {
      simulationAlpha = 0;
    }
  }

  function draw() {
    rafId = null;
    if (document.hidden) {
      return;
    }

    const w = canvas.clientWidth;
    const h = canvas.clientHeight;
    ctx.fillStyle = colors.bg;
    ctx.fillRect(0, 0, w, h);

    if (nodes.length === 0) {
      return;
    }

    if (simulationAlpha > 0.005 || draggedNode) {
      stepPhysics();
    }

    ctx.save();
    ctx.translate(w / 2 + offset.x, h / 2 + offset.y);
    ctx.scale(scale, scale);

    // Draw edges
    for (const e of edges) {
      const highlighted = hoveredNode && (e.source === hoveredNode || e.target === hoveredNode);
      ctx.beginPath();
      ctx.moveTo(e.source.x, e.source.y);
      ctx.lineTo(e.target.x, e.target.y);
      ctx.strokeStyle = highlighted ? colors.accent : colors.edge;
      ctx.globalAlpha = hoveredNode ? (highlighted ? 0.95 : 0.15) : 0.65;
      ctx.lineWidth = highlighted ? 2 / scale : 1.1 / scale;
      ctx.stroke();
    }

    // Draw nodes and labels
    for (const n of nodes) {
      const dimmed = hoveredNode && !cachedNeighbors.has(n);
      ctx.globalAlpha = dimmed ? 0.2 : 1;

      ctx.beginPath();
      ctx.arc(n.x, n.y, n.radius, 0, Math.PI * 2);
      if (centerId && n.id.toLowerCase() === centerId.toLowerCase()) {
        ctx.fillStyle = colors.accent;
        ctx.fill();
        ctx.lineWidth = 2.5 / scale;
        ctx.strokeStyle = colors.text;
        ctx.stroke();
      } else if (n.isResolved) {
        ctx.fillStyle = hoveredNode === n ? colors.accent : colors.node;
        ctx.fill();
      } else {
        ctx.fillStyle = colors.unresolved;
        ctx.fill();
      }

      if (scale > 0.55 || hoveredNode === n || (centerId && n.id.toLowerCase() === centerId.toLowerCase())) {
        ctx.font = `${Math.max(10, 12 / Math.sqrt(scale))}px "Segoe UI", "Microsoft JhengHei UI", sans-serif`;
        ctx.fillStyle = n.isResolved ? colors.text : colors.muted;
        ctx.textAlign = 'center';
        ctx.fillText(n.label, n.x, n.y + n.radius + 13);
      }
    }

    ctx.restore();
    if (simulationAlpha > 0.005 || draggedNode || isPanning) {
      scheduleFrame(false);
    }
  }

  function findNodeAt(sx, sy) {
    const pt = screenToWorld(sx, sy);
    for (let i = nodes.length - 1; i >= 0; i--) {
      const n = nodes[i];
      const dx = pt.x - n.x;
      const dy = pt.y - n.y;
      const hitR = n.radius + 5 / scale;
      if (dx * dx + dy * dy <= hitR * hitR) return n;
    }
    return null;
  }

  canvas.addEventListener('mousedown', (e) => {
    dragMoved = false;
    pointerDownPos = { x: e.offsetX, y: e.offsetY };
    const hit = findNodeAt(e.offsetX, e.offsetY);
    if (hit) {
      draggedNode = hit;
      scheduleFrame(true);
    } else {
      isPanning = true;
      panStart = { x: e.offsetX - offset.x, y: e.offsetY - offset.y };
      scheduleFrame(false);
    }
  });

  canvas.addEventListener('mousemove', (e) => {
    const dx = e.offsetX - pointerDownPos.x;
    const dy = e.offsetY - pointerDownPos.y;
    const passedThreshold = dx * dx + dy * dy >= DRAG_CLICK_THRESHOLD_SQ;

    if (draggedNode) {
      if (dragMoved || passedThreshold) {
        dragMoved = true;
        const pt = screenToWorld(e.offsetX, e.offsetY);
        draggedNode.x = pt.x;
        draggedNode.y = pt.y;
        scheduleFrame(true);
      }
    } else if (isPanning) {
      if (dragMoved || passedThreshold) {
        dragMoved = true;
      }
      offset.x = e.offsetX - panStart.x;
      offset.y = e.offsetY - panStart.y;
      scheduleFrame(false);
    } else {
      const nextHovered = findNodeAt(e.offsetX, e.offsetY);
      if (updateHoveredNode(nextHovered)) {
        canvas.style.cursor = hoveredNode ? 'pointer' : 'grab';
        scheduleFrame(false);
      }
    }
  });

  window.addEventListener('mouseup', () => {
    if (draggedNode && !dragMoved) {
      postToHost({
        type: 'graphNodeClicked',
        id: draggedNode.id,
        relativePath: draggedNode.relativePath || null,
        label: draggedNode.label,
        isResolved: !!draggedNode.isResolved,
      });
    }
    draggedNode = null;
    isPanning = false;
  });

  canvas.addEventListener('wheel', (e) => {
    e.preventDefault();
    const factor = e.deltaY < 0 ? 1.12 : 0.89;
    const nextScale = Math.max(0.25, Math.min(3.5, scale * factor));
    if (nextScale === scale) {
      return;
    }

    // Zoom anchored to the pointer position instead of the canvas center.
    const worldBefore = screenToWorld(e.offsetX, e.offsetY);
    scale = nextScale;
    offset.x = e.offsetX - canvas.clientWidth / 2 - worldBefore.x * scale;
    offset.y = e.offsetY - canvas.clientHeight / 2 - worldBefore.y * scale;
    scheduleFrame(false);
  }, { passive: false });

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', (event) => {
      const msg = event.data;
      if (!msg || !msg.type) return;
      if (msg.type === 'renderGraph') {
        loadGraph(msg.graph, msg.centerId);
      } else if (msg.type === 'focusNode') {
        const query = String(msg.query || '').trim().toLowerCase();
        if (!query) return;
        const found = nodes.find(
          (n) =>
            (n.label || '').toLowerCase().includes(query) ||
            (n.id || '').toLowerCase().includes(query)
        );
        if (found) {
          centerId = found.id;
          updateHoveredNode(found);
          scale = Math.max(scale, 0.85);
          offset.x = -found.x * scale;
          offset.y = -found.y * scale;
          scheduleFrame(true);
        }
      } else if (msg.type === 'applyTheme' && msg.tokens) {
        colors.bg = msg.tokens.surfaceBg;
        colors.node = msg.tokens.accent;
        colors.accent = msg.tokens.accentHover || msg.tokens.accent;
        colors.edge = msg.tokens.border;
        colors.text = msg.tokens.textPrimary;
        colors.muted = msg.tokens.textMuted;
        colors.unresolved = msg.tokens.textMuted;
        document.documentElement.style.setProperty('--g-bg', colors.bg);
        document.documentElement.style.setProperty('--g-muted', colors.muted);
        scheduleFrame(false);
      }
    });
  }

  postToHost({ type: 'graphReady' });
})();
