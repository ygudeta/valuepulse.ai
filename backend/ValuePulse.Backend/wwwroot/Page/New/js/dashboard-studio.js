'use strict';

const generateUUID = () => 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => {
    const r = crypto.getRandomValues(new Uint8Array(1))[0] & 15; return (c === 'x' ? r : (r & 0x3 | 0x8)).toString(16);
});

const convertStringsToNumbers = (obj) => {
    if (typeof obj === 'object' && obj !== null) {
        for (const key in obj) {
            const value = obj[key];
            if (typeof value === 'string' && !isNaN(value) && value.trim() !== '') obj[key] = Number(value);
            else if (typeof value === 'object') convertStringsToNumbers(value);
        }
    }
    return obj;
};

document.addEventListener('DOMContentLoaded', function () {
    // --- DOM REFS ---
    const dashboardContainer = document.getElementById('dashboard-container');
    const promptInput = document.getElementById('prompt-input');
    const generateBtn = document.getElementById('generate-btn');
    const saveBoardBtn = document.getElementById('save-board-btn');
    const addWidgetBtn = document.getElementById('add-widget-btn');
    const flowStateContainer = document.getElementById('flow-state-container');
    const configPanelContainer = document.getElementById('config-panel-container');
    const closePanelBtn = document.getElementById('close-panel-btn');
    const applyChangesBtn = document.getElementById('apply-changes-btn');
    const deleteWidgetBtn = document.getElementById('delete-widget-btn');
    const configWidgetName = document.getElementById('config-widget-name');
    const configWidgetType = document.getElementById('config-widget-type');
    const configPillsX = document.getElementById('config-pills-x');
    const configPillsY = document.getElementById('config-pills-y');
    const configAddXDropdown = document.getElementById('config-add-x');
    const configAddYDropdown = document.getElementById('config-add-y');
    const sourceTypeSelect = document.getElementById('source-type');
    const sourceEntitySelect = document.getElementById('source-entity');
    const addSourceBtn = document.getElementById('add-source-btn');
    const selectedSourcesDiv = document.getElementById('selected-sources');
    const widgetChatInput = document.getElementById('widget-chat-input');
    const widgetChatSend = document.getElementById('widget-chat-send');
    const widgetChatMessages = document.getElementById('widget-chat-messages');

    // --- STATE ---
    let sessionId = localStorage.getItem('vp_dashboard_sessionId') || generateUUID();
    localStorage.setItem('vp_dashboard_sessionId', sessionId);

    let currentDashboardState = { widgets: [], sources: [], semantics: [] };
    let currentlyEditingWidgetId = null;
    let grid = null;
    let layoutSyncTimer = null;
    let selectedSources = [];
    let sourcesCache = { product: null, query: null, repository: null };

    // --- GRIDSTACK ---
    const initializeGrid = () => {
        const gridEl = dashboardContainer.querySelector('.grid-stack');
        if (!gridEl) return;
        grid = GridStack.init({
            float: true, cellHeight: '80px', minRow: 1, column: 12, margin: 10,
            disableResize: false, disableDrag: false, animate: true
        }, gridEl);
        grid.on('added', (_, items) => {
            items.forEach(item => {
                const content = item.el.querySelector('.grid-stack-item-content');
                if (content && window.initializeDynamicContent) window.initializeDynamicContent(content);
            });
        });
        grid.on('resizestop', () => setTimeout(() => window.resizeActiveCharts && window.resizeActiveCharts(), 300));
        grid.on('change', (_, items) => {
            updateLocalStatePositions(items);
            scheduleSessionLayoutSync();
        });
    };

    const buildWidgetLayoutPlacements = () => {
        if (!currentDashboardState?.widgets?.length) return [];
        return currentDashboardState.widgets.map(w => ({
            id: w.id,
            grid: {
                x: w.grid?.x ?? 0,
                y: w.grid?.y ?? 0,
                w: w.grid?.w ?? 6,
                h: w.grid?.h ?? 4
            }
        }));
    };

    const flushSessionLayoutSync = async () => {
        layoutSyncTimer = null;
        if (connection.state !== signalR.HubConnectionState.Connected) return;
        if (!sessionId || !currentDashboardState?.widgets?.length) return;
        const placements = buildWidgetLayoutPlacements();
        try {
            await connection.invoke('SyncWidgetLayouts', sessionId, placements, null);
        } catch (e) {
            console.warn('SyncWidgetLayouts failed:', e);
        }
    };

    const scheduleSessionLayoutSync = () => {
        if (layoutSyncTimer) clearTimeout(layoutSyncTimer);
        layoutSyncTimer = setTimeout(flushSessionLayoutSync, 450);
    };
    initializeGrid();

    const updateLocalStatePositions = (items) => {
        if (!currentDashboardState?.widgets) return;
        items.forEach(item => {
            const w = currentDashboardState.widgets.find(w => w.id === item.id);
            if (w) w.grid = { x: item.x, y: item.y, w: item.w, h: item.h };
        });
    };

    // --- SIGNALR ---
    const connection = new signalR.HubConnectionBuilder()
        .withUrl('/hub/dashboardHub')
        .withAutomaticReconnect()
        .configureLogging(signalR.LogLevel.Information)
        .build();

    async function startConnection() {
        try { await connection.start(); console.log('SignalR Connected.'); }
        catch (err) { setTimeout(startConnection, 5000); }
    }
    startConnection();

    connection.on('ReceiveFlowState', (payload) => {
        const step = payload.Step || payload.step;
        const status = payload.Status || payload.status;
        const data = payload.data || payload.Data || payload.Payload || payload.payload;
        updateFlowStateUI(step, status, data);
    });

    connection.on('LayoutPreview', (payload) => console.log('Skeleton board:', payload));

    // --- SOURCE LOADING ---
    const loadSourceEntities = async (type) => {
        if (sourcesCache[type]) {
            populateEntityDropdown(sourcesCache[type], type);
            return;
        }
        sourceEntitySelect.innerHTML = '<option value="">Loading...</option>';
        try {
            let items = [];
            if (type === 'product') {
                const res = await fetch('/products?limit=10');
                const json = await res.json();
                items = (json.data || []).map(p => ({ id: p.id, name: p.name }));
            } else if (type === 'query') {
                const res = await fetch('/explorer?limit=10');
                const json = await res.json();
                items = (json.data || []).map(e => ({ id: e.id, name: e.name || `Query #${e.id}` }));
            } else if (type === 'repository') {
                const res = await fetch('/repository?limit=10');
                const json = await res.json();
                items = (json.data || []).map(r => ({ id: r.id || r.key, name: r.name || r.fullName || r.id }));
            }
            sourcesCache[type] = items;
            populateEntityDropdown(items, type);
        } catch (err) {
            console.error('Failed to load sources:', err);
            sourceEntitySelect.innerHTML = '<option value="">Error loading</option>';
        }
    };

    const populateEntityDropdown = (items, type) => {
        sourceEntitySelect.innerHTML = '<option value="">Select...</option>';
        items.forEach(item => {
            const opt = document.createElement('option');
            opt.value = item.id;
            opt.textContent = item.name;
            sourceEntitySelect.appendChild(opt);
        });
    };

    sourceTypeSelect.addEventListener('change', () => loadSourceEntities(sourceTypeSelect.value));
    loadSourceEntities('product');

    addSourceBtn.addEventListener('click', () => {
        const type = sourceTypeSelect.value;
        const entity = sourceEntitySelect.value;
        const entityText = sourceEntitySelect.options[sourceEntitySelect.selectedIndex]?.text;
        if (!entity) return;
        if (selectedSources.find(s => s.from === type && s.entity === entity)) return;
        selectedSources.push({ from: type, entity: entity });
        renderSelectedSources();
    });

    const renderSelectedSources = () => {
        selectedSourcesDiv.innerHTML = '';
        selectedSources.forEach((src, i) => {
            const colorClass = src.from === 'product' ? 'source-tag-product' : src.from === 'query' ? 'source-tag-query' : 'source-tag-repository';
            const cached = sourcesCache[src.from];
            const name = cached ? (cached.find(c => String(c.id) === String(src.entity))?.name || src.entity) : src.entity;
            const tag = document.createElement('span');
            tag.className = `source-tag ${colorClass} animate-fade-in`;
            tag.innerHTML = `${src.from}: ${name} <span class="remove-source" data-index="${i}">&times;</span>`;
            selectedSourcesDiv.appendChild(tag);
        });
        selectedSourcesDiv.querySelectorAll('.remove-source').forEach(btn => {
            btn.addEventListener('click', (e) => {
                selectedSources.splice(parseInt(e.target.dataset.index), 1);
                renderSelectedSources();
            });
        });
    };

    // --- FLOW STATE UI ---
    function updateFlowStateUI(stepName, status, data) {
        let icon = '', colorClass = 'text-zinc-600 dark:text-zinc-400', containerClass = 'border-l-2 border-transparent pl-3 py-1';
        if (status === 'working') {
            icon = `<svg class="animate-spin h-4 w-4 mr-2 text-sky-600 flex-shrink-0" xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24"><circle class="opacity-25" cx="12" cy="12" r="10" stroke="currentColor" stroke-width="4"></circle><path class="opacity-75" fill="currentColor" d="M4 12a8 8 0 018-8V0C5.373 0 0 5.373 0 12h4zm2 5.291A7.962 7.962 0 014 12H0c0 3.042 1.135 5.824 3 7.938l3-2.647z"></path></svg>`;
            colorClass = 'text-sky-600'; containerClass = 'border-l-2 border-sky-600/50 bg-sky-50/50 dark:bg-sky-900/10 pl-3 py-2 rounded-r-md';
        } else if (status === 'success') {
            icon = `<svg class="h-4 w-4 mr-2 text-emerald-500 flex-shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M5 13l4 4L19 7" /></svg>`;
            colorClass = 'text-emerald-600 dark:text-emerald-400'; containerClass = 'border-l-2 border-emerald-500 pl-3 py-2';
        } else if (status === 'error') {
            icon = `<svg class="h-4 w-4 mr-2 text-red-500 flex-shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M12 9v2m0 4h.01m-6.938 4h13.856c1.54 0 2.502-1.667 1.732-3L13.732 4c-.77-1.333-2.694-1.333-3.464 0L3.34 16c-.77 1.333.192 3 1.732 3z" /></svg>`;
            colorClass = 'text-red-600 dark:text-red-400 font-medium';
        } else if (status === 'info') {
            icon = `<svg class="h-4 w-4 mr-2 text-indigo-500 flex-shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M13 16h-1v-4h-1m1-4h.01M21 12a9 9 0 11-18 0 9 9 0 0118 0z" /></svg>`;
            colorClass = 'text-indigo-600 dark:text-indigo-400';
        }
        let detailsHtml = '';
        if (Array.isArray(data) && data.length > 0 && typeof data[0] === 'string') {
            const items = data.map(s => `<li class="flex items-start gap-2 mb-1"><span class="mt-1.5 h-1 w-1 rounded-full bg-zinc-400 shrink-0"></span><span>${s}</span></li>`).join('');
            detailsHtml = `<div class="mt-2 ml-6 p-3 bg-zinc-50 dark:bg-zinc-800/50 rounded-md text-xs text-zinc-600 dark:text-zinc-400 border border-zinc-200 dark:border-zinc-700"><div class="text-[10px] uppercase tracking-wider font-bold text-zinc-400 mb-1">AI Reasoning</div><ul class="leading-relaxed">${items}</ul></div>`;
        }
        flowStateContainer.innerHTML = `<div class="flex flex-col animate-fade-in"><div class="flex items-center ${containerClass}">${icon}<span class="${colorClass} text-sm font-medium">${stepName}</span></div>${detailsHtml}</div>`;
    }

    // --- WIDGET RENDERING ---
    const createWidgetElement = (widget) => {
        const el = document.createElement('div');
        el.className = 'grid-stack-item';
        el.setAttribute('gs-id', widget.id);
        if (widget.grid) {
            if (widget.grid.x >= 0) el.setAttribute('gs-x', widget.grid.x);
            if (widget.grid.y >= 0) el.setAttribute('gs-y', widget.grid.y);
            if (widget.grid.w > 0) el.setAttribute('gs-w', widget.grid.w);
            if (widget.grid.h > 0) el.setAttribute('gs-h', widget.grid.h);
        }
        const contentWrapper = document.createElement('div');
        contentWrapper.className = 'grid-stack-item-content';
        const card = document.createElement('div');
        card.className = 'w-full h-full flex flex-col';
        const header = document.createElement('div');
        header.className = 'widget-header';
        header.innerHTML = `
            <h3 class="widget-title" title="${widget.name}">${widget.name}</h3>
            <button onclick="window.openConfigurationPanel('${widget.id}')" class="widget-menu-btn" title="Configure">
                <svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" viewBox="0 0 16 16"><path d="M3 9.5a1.5 1.5 0 1 1 0-3 1.5 1.5 0 0 1 0 3m5 0a1.5 1.5 0 1 1 0-3 1.5 1.5 0 0 1 0 3m5 0a1.5 1.5 0 1 1 0-3 1.5 1.5 0 0 1 0 3"/></svg>
            </button>`;
        const contentBody = document.createElement('div');
        contentBody.className = 'widget-content-body relative';
        if (widget.option) convertStringsToNumbers(widget.option);

        let chunk = { type: 'chart', data: widget.option };
        if (widget.type?.toLowerCase() === 'kpi') {
            chunk = { type: 'kpi', data: { value: widget.option ? (widget.option.value || widget.option.Value) : 'N/A', title: widget.name } };
        } else if (widget.type?.toLowerCase() === 'table') {
            chunk = { type: 'table', data: widget.option };
        } else if (widget.type?.toLowerCase() === 'map') {
            chunk = { type: 'chart', data: widget.option };
        }

        if (window.renderChunk) {
            const rendered = window.renderChunk(chunk);
            if (rendered) contentBody.appendChild(rendered);
        } else {
            contentBody.innerHTML = '<div class="p-4 text-red-500">Error: renderChunk not loaded</div>';
        }

        card.appendChild(header);
        card.appendChild(contentBody);
        contentWrapper.appendChild(card);
        el.appendChild(contentWrapper);
        return el;
    };

    const renderDashboardGrid = () => {
        if (!grid) return;
        grid.removeAll();
        if (!currentDashboardState?.widgets) return;
        grid.batchUpdate();
        currentDashboardState.widgets.forEach(w => grid.addWidget(createWidgetElement(w)));
        grid.commit();
    };

    // --- CONFIG PANEL ---
    const findDefinition = (id, widgetSemanticId) => {
        if (currentDashboardState.semantics?.length > 0) {
            const ds = widgetSemanticId
                ? currentDashboardState.semantics.find(s => s.id === widgetSemanticId)
                : currentDashboardState.semantics[0];
            if (ds) {
                const m = (ds.measures || []).find(m => m.id === id);
                if (m) return { ...m, flag: 'measure' };
                const d = (ds.dimensions || []).find(d => d.id === id);
                if (d) return { ...d, flag: 'dimension' };
                const c = (ds.columns || []).find(c => c.id === id);
                if (c) return { ...c, flag: 'dimension' };
            }
        }
        return { id, name: id, flag: 'unknown' };
    };

    const renderPill = (item, axis) => {
        const pill = document.createElement('div');
        pill.className = 'pill';
        pill.dataset.id = item.id;
        const icon = item.flag?.toLowerCase() === 'measure' ? '#' : 'Ab';
        pill.innerHTML = `<span class="flex items-center overflow-hidden"><span class="pill-icon flex-shrink-0">${icon}</span><span class="truncate" title="${item.name}">${item.name}</span></span>
            <button class="remove-pill-btn flex-shrink-0" onclick="window.removePill('${item.id}', '${axis}')"><svg class="h-3 w-3" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="3" d="M6 18L18 6M6 6l12 12"></path></svg></button>`;
        return pill;
    };

    const populateDropdown = (selectElement, widget, existingIds) => {
        selectElement.innerHTML = '<option value="">+ Add field</option>';
        const ds = currentDashboardState.semantics?.find(s => s.id === widget.semantic) || currentDashboardState.semantics?.[0];
        if (!ds) return;
        const availMeasures = (ds.measures || []).filter(m => !existingIds.has(m.id));
        const availDims = (ds.dimensions || []).filter(d => !existingIds.has(d.id));
        if (availMeasures.length > 0) {
            const g = document.createElement('optgroup'); g.label = 'Measures';
            availMeasures.forEach(m => g.appendChild(new Option(`# ${m.name}`, m.id)));
            selectElement.appendChild(g);
        }
        if (availDims.length > 0) {
            const g = document.createElement('optgroup'); g.label = 'Dimensions';
            availDims.forEach(d => g.appendChild(new Option(`Ab ${d.name}`, d.id)));
            selectElement.appendChild(g);
        }
    };

    const hydrate = (list, widget) => {
        if (!list) return [];
        return list.map(item => typeof item === 'string' ? findDefinition(item, widget.semantic) : item);
    };

    const updatePillsAndDropdowns = (widget) => {
        configPillsX.innerHTML = ''; configPillsY.innerHTML = '';
        const metrics = widget.metrics || { x: [], y: [] };
        const xItems = hydrate(metrics.x, widget);
        const yItems = hydrate(metrics.y, widget);
        xItems.forEach(item => configPillsX.appendChild(renderPill(item, 'x')));
        yItems.forEach(item => configPillsY.appendChild(renderPill(item, 'y')));
        const allIds = new Set([...xItems.map(i => i.id), ...yItems.map(i => i.id)]);
        populateDropdown(configAddXDropdown, widget, allIds);
        populateDropdown(configAddYDropdown, widget, allIds);
    };

    window.openConfigurationPanel = (widgetId) => {
        currentlyEditingWidgetId = widgetId;
        const w = currentDashboardState?.widgets.find(w => w.id === widgetId);
        if (!w) return;
        configWidgetName.value = w.name;
        configWidgetType.value = w.type;
        updatePillsAndDropdowns(w);
        widgetChatMessages.innerHTML = '';
        configPanelContainer.classList.add('visible');
    };

    window.removePill = (id, axis) => {
        const w = currentDashboardState?.widgets.find(w => w.id === currentlyEditingWidgetId);
        if (!w?.metrics) return;
        const list = axis === 'x' ? w.metrics.x : w.metrics.y;
        if (!list) return;
        const idx = list.findIndex(item => (typeof item === 'string' ? item === id : item.id === id));
        if (idx > -1) { list.splice(idx, 1); updatePillsAndDropdowns(w); }
    };

    const closeConfigurationPanel = () => { configPanelContainer.classList.remove('visible'); currentlyEditingWidgetId = null; };

    const addFieldFromDropdown = (axis) => {
        const w = currentDashboardState?.widgets.find(w => w.id === currentlyEditingWidgetId);
        if (!w) return;
        const dd = axis === 'x' ? configAddXDropdown : configAddYDropdown;
        const selectedId = dd.value;
        if (!selectedId) return;
        const field = findDefinition(selectedId, w.semantic);
        if (field) {
            if (!w.metrics) w.metrics = { x: [], y: [], single: [] };
            if (!w.metrics[axis]) w.metrics[axis] = [];
            w.metrics[axis].push(field);
            updatePillsAndDropdowns(w);
        }
        dd.value = '';
    };

    // --- ACTIONS ---

    const generateDashboard = async () => {
        flowStateContainer.innerHTML = '<span class="text-zinc-400 italic">Initializing...</span>';
        const userPrompt = promptInput.value.trim();
        if (!userPrompt) return;
        if (selectedSources.length === 0) { alert('Please add at least one data source.'); return; }

        if (grid) grid.removeAll();
        currentDashboardState = { widgets: [], sources: [], semantics: [] };
        generateBtn.disabled = true; generateBtn.textContent = 'Thinking...';

        const boardRequest = { sessionId, userPrompt, sources: selectedSources };
        try {
            const response = await connection.invoke('CreateDashboard', boardRequest);
            console.log('Dashboard generated:', response);
            if (response) { currentDashboardState = response; renderDashboardGrid(); }
            else updateFlowStateUI('No dashboard returned', 'error');
        } catch (err) {
            console.error(err); updateFlowStateUI('Generation Failed', 'error');
        } finally {
            generateBtn.disabled = false; generateBtn.textContent = 'Generate Dashboard';
        }
    };

    const applyWidgetChanges = async () => {
        if (!currentlyEditingWidgetId) return;
        const w = currentDashboardState.widgets.find(w => w.id === currentlyEditingWidgetId);
        if (!w) return;

        applyChangesBtn.disabled = true; applyChangesBtn.textContent = 'Regenerating...';

        const mapToDtoList = (list) => (list || []).map(item => (typeof item === 'object' && item !== null) ? (item.id || item.name) : item);

        const updateRequest = {
            id: currentlyEditingWidgetId,
            name: configWidgetName.value,
            type: configWidgetType.value,
            note: w.note || null,
            query: '',
            grid: { x: parseInt(w.grid?.x || 0), y: parseInt(w.grid?.y || 0), w: parseInt(w.grid?.w || 6), h: parseInt(w.grid?.h || 5) },
            metrics: { x: mapToDtoList(w.metrics?.x), y: mapToDtoList(w.metrics?.y), single: mapToDtoList(w.metrics?.single) },
            series: [], option: null
        };

        try {
            const updated = await connection.invoke('RegenerateWidget', updateRequest, sessionId);
            if (updated) {
                const idx = currentDashboardState.widgets.findIndex(w => w.id === currentlyEditingWidgetId);
                if (idx !== -1) currentDashboardState.widgets[idx] = updated;
                const oldEl = document.querySelector(`.grid-stack-item[gs-id='${currentlyEditingWidgetId}']`);
                if (oldEl && grid) { grid.removeWidget(oldEl, false); grid.addWidget(createWidgetElement(updated)); }
                closeConfigurationPanel();
            }
        } catch (err) { console.error(err); alert('Regeneration failed: ' + err.toString()); }
        finally { applyChangesBtn.disabled = false; applyChangesBtn.textContent = 'Apply Changes'; }
    };

    const deleteWidget = async () => {
        if (!currentlyEditingWidgetId) return;
        const removedId = currentlyEditingWidgetId;
        const idx = currentDashboardState.widgets.findIndex(w => w.id === removedId);
        if (idx !== -1) currentDashboardState.widgets.splice(idx, 1);
        const el = document.querySelector(`.grid-stack-item[gs-id='${removedId}']`);
        if (el && grid) grid.removeWidget(el);
        closeConfigurationPanel();
        if (connection.state === signalR.HubConnectionState.Connected && sessionId) {
            try {
                await connection.invoke('SyncWidgetLayouts', sessionId, null, [removedId]);
            } catch (e) {
                console.warn('SyncWidgetLayouts (delete) failed:', e);
            }
        }
    };

    const saveDashboard = async () => {
        if (!currentDashboardState?.widgets?.length) { alert('Nothing to save.'); return; }
        saveBoardBtn.disabled = true; saveBoardBtn.innerHTML = 'Saving...';
        try {
            const payload = { ...currentDashboardState, sources: currentDashboardState.sources?.length ? currentDashboardState.sources : selectedSources.map(s => ({ from: s.from, entity: s.entity })) };
            const method = currentDashboardState.id ? 'PUT' : 'POST';
            const url = currentDashboardState.id ? `/bi/${currentDashboardState.id}` : '/bi';
            const res = await fetch(url, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(payload) });
            if (res.ok) {
                const result = await res.json();
                if (result.data?.id) currentDashboardState.id = result.data.id;
                saveBoardBtn.innerHTML = 'Saved!';
                setTimeout(() => { saveBoardBtn.innerHTML = '<svg class="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M8 7H5a2 2 0 00-2 2v9a2 2 0 002 2h14a2 2 0 002-2V9a2 2 0 00-2-2h-3m-1 4l-3 3m0 0l-3-3m3 3V4"></path></svg> Save Board'; saveBoardBtn.disabled = false; }, 2000);
            } else throw new Error('API responded with ' + res.status);
        } catch (err) { console.error(err); alert('Save failed: ' + err.message); saveBoardBtn.disabled = false; saveBoardBtn.textContent = 'Save Board'; }
    };

    const addNewWidget = async () => {
        addWidgetBtn.disabled = true; addWidgetBtn.textContent = 'Creating...';
        const req = { name: 'New Widget', type: 'bar', query: '', grid: { x: 0, y: 0, w: 6, h: 5 }, metrics: { x: [], y: [], single: [] }, series: [] };
        try {
            const created = await connection.invoke('CreateWidget', req, sessionId);
            if (created) {
                if (!currentDashboardState) currentDashboardState = { widgets: [], sources: [], semantics: [] };
                currentDashboardState.widgets.push(created);
                grid.addWidget(createWidgetElement(created));
                window.openConfigurationPanel(created.id);
            }
        } catch (err) { console.error(err); alert('Failed to create widget.'); }
        finally { addWidgetBtn.disabled = false; addWidgetBtn.innerHTML = '<svg class="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M12 4v16m8-8H4"></path></svg> Add Widget'; }
    };

    // --- WIDGET CHAT ---
    const sendWidgetChat = async () => {
        if (!currentlyEditingWidgetId) return;
        const text = widgetChatInput.value.trim();
        if (!text) return;
        widgetChatInput.value = '';

        const userMsg = document.createElement('div');
        userMsg.className = 'text-right';
        userMsg.innerHTML = `<span class="inline-block bg-sky-100 dark:bg-sky-900/40 text-sky-800 dark:text-sky-200 rounded-lg px-3 py-1.5 text-xs">${text.replace(/</g, '&lt;')}</span>`;
        widgetChatMessages.appendChild(userMsg);
        widgetChatMessages.scrollTop = widgetChatMessages.scrollHeight;

        try {
            const response = await connection.invoke('ChatWithWidget', { sessionId, widgetId: currentlyEditingWidgetId, userPrompt: text });
            if (response?.chunks) {
                response.chunks.forEach(chunk => {
                    const el = window.renderChunk(chunk);
                    if (el) {
                        const wrapper = document.createElement('div');
                        wrapper.className = 'text-left text-xs';
                        wrapper.appendChild(el);
                        widgetChatMessages.appendChild(wrapper);
                    }
                });
                if (window.initializeDynamicContent) window.initializeDynamicContent(widgetChatMessages);
            }
        } catch (err) {
            console.error(err);
            const errMsg = document.createElement('div');
            errMsg.className = 'text-left text-xs text-red-500';
            errMsg.textContent = 'Error: ' + err.toString();
            widgetChatMessages.appendChild(errMsg);
        }
        widgetChatMessages.scrollTop = widgetChatMessages.scrollHeight;
    };

    // --- EVENT LISTENERS ---
    generateBtn.addEventListener('click', generateDashboard);
    saveBoardBtn.addEventListener('click', saveDashboard);
    addWidgetBtn.addEventListener('click', addNewWidget);
    closePanelBtn.addEventListener('click', closeConfigurationPanel);
    applyChangesBtn.addEventListener('click', applyWidgetChanges);
    deleteWidgetBtn.addEventListener('click', deleteWidget);
    configAddXDropdown.addEventListener('change', () => addFieldFromDropdown('x'));
    configAddYDropdown.addEventListener('change', () => addFieldFromDropdown('y'));
    configPanelContainer.addEventListener('click', (e) => { if (e.target === configPanelContainer) closeConfigurationPanel(); });
    widgetChatSend.addEventListener('click', sendWidgetChat);
    widgetChatInput.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); sendWidgetChat(); } });
});
