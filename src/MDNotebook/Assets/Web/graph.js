(() => {
  const canvas = document.getElementById('graph-canvas');
  const emptyEl = document.getElementById('graph-empty');
  const ctx = canvas.getContext('2d');

  let nodes = [];
  let edges = [];
  let centerId = null;
  let hoveredNode = null;
  let draggedNode = null;
  let isPanning = false;
  let panStart = { x: 0, y: 0 };
  let offset = { x: 0, y: 0 };
  let scale = 1;
  let dragMoved = false;
  let rafId = null;
  let simulationAlpha = 0;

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

  function loadGraph(data, activeCenterId) {
    centerId = activeCenterId || null;
    const rawNodes = data?.nodes || [];
    const rawEdges = data?.edges || [];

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

    for (let i = 0; i < nodes.length; i++) {
      const a = nodes[i];
      for (let j = i + 1; j < nodes.length; j++) {
        const b = nodes[j];
        let dx = b.x - a.x;
        let dy = b.y - a.y;
        let distSq = dx * dx + dy * dy + 1;
        let force = repulsion / distSq;
        let dist = Math.sqrt(distSq);
        let fx = (dx / dist) * force;
        let fy = (dy / dist) * force;
        a.vx -= fx;
        a.vy -= fy;
        b.vx += fx;
        b.vy += fy;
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

    const neighbors = new Set();
    if (hoveredNode) {
      neighbors.add(hoveredNode);
      for (const e of edges) {
        if (e.source === hoveredNode) neighbors.add(e.target);
        if (e.target === hoveredNode) neighbors.add(e.source);
      }
    }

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
      const dimmed = hoveredNode && !neighbors.has(n);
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
    if (draggedNode) {
      dragMoved = true;
      const pt = screenToWorld(e.offsetX, e.offsetY);
      draggedNode.x = pt.x;
      draggedNode.y = pt.y;
      scheduleFrame(true);
    } else if (isPanning) {
      dragMoved = true;
      offset.x = e.offsetX - panStart.x;
      offset.y = e.offsetY - panStart.y;
      scheduleFrame(false);
    } else {
      const nextHovered = findNodeAt(e.offsetX, e.offsetY);
      if (nextHovered !== hoveredNode) {
        hoveredNode = nextHovered;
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
    scale = Math.max(0.25, Math.min(3.5, scale * factor));
    scheduleFrame(false);
  }, { passive: false });

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', (event) => {
      const msg = event.data;
      if (!msg || !msg.type) return;
      if (msg.type === 'renderGraph') {
        loadGraph(msg.graph, msg.centerId);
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
