'use strict';

document.addEventListener('DOMContentLoaded', function () {
    // --- DOM ---
    const sourceTypeSelect = document.getElementById('source-type');
    const sourceEntitySelect = document.getElementById('source-entity');
    const connectBtn = document.getElementById('connect-btn');
    const tablesList = document.getElementById('tables-list');
    const exploreChat = document.getElementById('explore-chat');
    const exploreInput = document.getElementById('explore-input');
    const exploreSend = document.getElementById('explore-send');
    const schemaContent = document.getElementById('schema-content');
    const sampleContent = document.getElementById('sample-content');
    const profileContent = document.getElementById('profile-content');
    const sqlEditor = document.getElementById('sql-editor');
    const runSqlBtn = document.getElementById('run-sql-btn');
    const sqlResult = document.getElementById('sql-result');

    // --- STATE ---
    let sessionId = localStorage.getItem('vp_explore_sessionId') || uuidv4();
    localStorage.setItem('vp_explore_sessionId', sessionId);
    let activeSource = null;
    let sourcesCache = { product: null, query: null, repository: null };
    let loadedDatasets = [];

    // --- SIGNALR ---
    const dashboardConnection = new signalR.HubConnectionBuilder()
        .withUrl('/hub/dashboardHub')
        .withAutomaticReconnect()
        .configureLogging(signalR.LogLevel.Information)
        .build();

    const agentConnection = new signalR.HubConnectionBuilder()
        .withUrl('/hub/agentHub')
        .withAutomaticReconnect()
        .configureLogging(signalR.LogLevel.Information)
        .build();

    async function startConnections() {
        try { await dashboardConnection.start(); console.log('DashboardHub connected.'); } catch (e) { setTimeout(startConnections, 5000); }
        try { await agentConnection.start(); console.log('AgentHub connected.'); } catch (e) { setTimeout(startConnections, 5000); }
    }
    startConnections();

    agentConnection.on('ReceiveReasoningStep', (msg) => {
        const statusEl = exploreChat.querySelector('#explore-status');
        if (statusEl) statusEl.textContent = msg;
    });

    agentConnection.on('ReceiveInPlaceUpdate', (targetId, newContent) => {
        hideThinkingIndicator();
        const el = exploreChat.querySelector(`[data-message-id='${targetId}']`);
        if (el) {
            const newBubble = createAgentMessageBubble(newContent);
            el.replaceWith(newBubble);
            initializeDynamicContent(newBubble);
        } else {
            displayAgentMessage(newContent);
        }
    });

    // --- TAB LOGIC ---
    document.querySelectorAll('.tab-btn').forEach(btn => {
        btn.addEventListener('click', () => {
            document.querySelectorAll('.tab-btn').forEach(b => b.classList.remove('active'));
            document.querySelectorAll('.tab-panel').forEach(p => p.classList.add('hidden'));
            btn.classList.add('active');
            document.getElementById('tab-' + btn.dataset.tab).classList.remove('hidden');
        });
    });

    // --- SOURCE LOADING ---
    const loadSourceEntities = async (type) => {
        if (sourcesCache[type]) { populateEntityDropdown(sourcesCache[type]); return; }
        sourceEntitySelect.innerHTML = '<option value="">Loading...</option>';
        try {
            let items = [];
            if (type === 'product') {
                const res = await fetch('/products?limit=100');
                const json = await res.json();
                items = (json.data || []).map(p => ({ id: String(p.id), name: p.name }));
            } else if (type === 'query') {
                const res = await fetch('/explorer?limit=100');
                const json = await res.json();
                items = (json.data || []).map(e => ({ id: String(e.id), name: e.name || `Query #${e.id}` }));
            } else if (type === 'repository') {
                const res = await fetch('/repository?limit=100');
                const json = await res.json();
                items = (json.data || []).map(r => ({ id: r.id || r.key, name: r.name || r.fullName || r.id }));
            }
            sourcesCache[type] = items;
            populateEntityDropdown(items);
        } catch (err) {
            console.error('Failed to load sources:', err);
            sourceEntitySelect.innerHTML = '<option value="">Error</option>';
        }
    };

    const populateEntityDropdown = (items) => {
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

    // --- CONNECT TO SOURCE ---
    connectBtn.addEventListener('click', async () => {
        const type = sourceTypeSelect.value;
        const entity = sourceEntitySelect.value;
        if (!entity) return;

        const cached = sourcesCache[type];
        const name = cached ? (cached.find(c => c.id === entity)?.name || entity) : entity;
        activeSource = { from: type, entity, name };

        connectBtn.disabled = true; connectBtn.textContent = 'Connecting...';

        // Reset session
        sessionId = uuidv4();
        localStorage.setItem('vp_explore_sessionId', sessionId);

        try {
            const boardRequest = { sessionId, userPrompt: 'explore', sources: [{ from: type, entity }] };
            const datasets = await dashboardConnection.invoke('GetSourceDefinitions', boardRequest);
            console.log('Source definitions:', datasets);
            loadedDatasets = datasets || [];
            renderTablesList(datasets);
        } catch (err) {
            console.error('Failed to connect:', err);
            tablesList.innerHTML = '<p class="text-red-500 text-xs">Failed to load tables.</p>';
        } finally {
            connectBtn.disabled = false; connectBtn.textContent = 'Connect';
        }
    });

    const renderTablesList = (datasets) => {
        tablesList.innerHTML = '';
        if (!datasets?.length) { tablesList.innerHTML = '<p class="text-zinc-400 text-xs italic">No tables found.</p>'; return; }

        datasets.forEach(ds => {
            const dsGroup = document.createElement('div');
            dsGroup.className = 'mb-3';

            const header = document.createElement('div');
            header.className = 'text-xs font-bold text-zinc-500 dark:text-zinc-400 uppercase tracking-wider mb-1 px-2';
            header.textContent = ds.name || ds.id;
            dsGroup.appendChild(header);

            const dims = ds.dimensions || [];
            const measures = ds.measures || [];
            const cols = ds.columns || [];
            const allCols = [...dims.map(d => ({ ...d, flag: 'dim' })), ...measures.map(m => ({ ...m, flag: 'measure' })), ...cols.map(c => ({ ...c, flag: 'col' }))];

            const tableBtn = document.createElement('button');
            tableBtn.className = 'w-full text-left px-2 py-1.5 rounded-md hover:bg-zinc-100 dark:hover:bg-zinc-800 text-sm flex items-center gap-2 transition-colors';
            tableBtn.innerHTML = `
                <svg class="w-4 h-4 text-zinc-400 flex-shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M3 10h18M3 14h18m-9-4v8m-7 0h14a2 2 0 002-2V8a2 2 0 00-2-2H5a2 2 0 00-2 2v8a2 2 0 002 2z"/></svg>
                <span class="truncate">${ds.name || ds.id}</span>
                <span class="text-[10px] text-zinc-400 ml-auto flex-shrink-0">${allCols.length} cols</span>`;
            tableBtn.addEventListener('click', () => selectTable(ds));
            dsGroup.appendChild(tableBtn);

            tablesList.appendChild(dsGroup);
        });
    };

    // --- TABLE SELECTION ---
    const selectTable = (dataset) => {
        renderSchema(dataset);
        renderSamplePlaceholder(dataset);
        renderProfilePlaceholder(dataset);
        sqlEditor.value = buildSampleQuery(dataset.name || dataset.id);
    };

    const buildSampleQuery = (tableName) => `SELECT * FROM ${tableName} LIMIT 10`;

    const renderSchema = (dataset) => {
        const dims = dataset.dimensions || [];
        const measures = dataset.measures || [];
        const cols = dataset.columns || [];

        let html = `<div class="mb-6"><h2 class="text-lg font-semibold mb-1">${dataset.name || dataset.id}</h2>
            <div class="flex gap-2 mb-4">
                <span class="source-tag source-tag-product">${dataset.type || 'physical'}</span>
                <span class="text-xs text-zinc-400">${dims.length} dimensions, ${measures.length} measures</span>
            </div></div>`;

        const renderColTable = (title, items, flag) => {
            if (!items.length) return '';
            const rows = items.map(item => `<tr class="border-b border-zinc-100 dark:border-zinc-800">
                <td class="py-2 px-3 text-sm font-mono">${item.name}</td>
                <td class="py-2 px-3 text-xs text-zinc-500">${item.type || item.dataType || '-'}</td>
                <td class="py-2 px-3"><span class="text-[10px] px-1.5 py-0.5 rounded-full ${flag === 'measure' ? 'bg-blue-100 text-blue-700 dark:bg-blue-900/40 dark:text-blue-300' : 'bg-green-100 text-green-700 dark:bg-green-900/40 dark:text-green-300'}">${flag}</span></td>
                <td class="py-2 px-3 text-xs text-zinc-400 max-w-xs truncate">${item.label || item.description || ''}</td>
            </tr>`).join('');
            return `<div class="mb-6">
                <h3 class="text-sm font-semibold mb-2 text-zinc-600 dark:text-zinc-300">${title}</h3>
                <div class="border rounded-lg overflow-hidden border-zinc-200 dark:border-zinc-800">
                    <table class="w-full"><thead><tr class="bg-zinc-50 dark:bg-zinc-800/50 text-xs text-zinc-500 uppercase tracking-wider">
                        <th class="py-2 px-3 text-left">Column</th><th class="py-2 px-3 text-left">Type</th><th class="py-2 px-3 text-left">Role</th><th class="py-2 px-3 text-left">Label</th>
                    </tr></thead><tbody>${rows}</tbody></table>
                </div></div>`;
        };

        html += renderColTable('Dimensions', dims, 'dimension');
        html += renderColTable('Measures', measures, 'measure');
        if (cols.length) html += renderColTable('Columns', cols, 'column');

        schemaContent.innerHTML = html;
    };

    const renderSamplePlaceholder = (dataset) => {
        sampleContent.innerHTML = `<div class="text-center py-8">
            <p class="text-zinc-500 text-sm mb-3">Load sample data for <strong>${dataset.name || dataset.id}</strong></p>
            <button id="load-sample-btn" class="px-4 py-2 bg-emerald-600 text-white rounded-lg text-sm font-medium hover:bg-emerald-500 transition-colors">Load Sample</button>
        </div>`;
        document.getElementById('load-sample-btn').addEventListener('click', () => loadSampleData(dataset));
    };

    const renderProfilePlaceholder = (dataset) => {
        profileContent.innerHTML = `<div class="text-center py-8">
            <p class="text-zinc-500 text-sm mb-3">Profile <strong>${dataset.name || dataset.id}</strong></p>
            <button id="load-profile-btn" class="px-4 py-2 bg-emerald-600 text-white rounded-lg text-sm font-medium hover:bg-emerald-500 transition-colors">Run Profile</button>
        </div>`;
        document.getElementById('load-profile-btn').addEventListener('click', () => loadProfile(dataset));
    };

    // --- SAMPLE DATA ---
    const loadSampleData = async (dataset) => {
        sampleContent.innerHTML = '<div class="text-center py-8"><div class="animate-spin inline-block h-6 w-6 border-2 border-emerald-600 border-t-transparent rounded-full"></div><p class="text-zinc-400 text-sm mt-2">Loading sample...</p></div>';
        const tableName = dataset.name || dataset.id;
        const sql = buildSampleQuery(tableName);
        try {
            const result = await dashboardConnection.invoke('ExecuteRawSql', sql, sessionId);
            console.log('Sample result:', result);
            if (result) {
                renderQueryResult(result, sampleContent, tableName);
            } else {
                sampleContent.innerHTML = '<p class="text-zinc-400 text-sm">No data returned.</p>';
            }
        } catch (err) {
            console.error(err);
            sampleContent.innerHTML = `<p class="text-red-500 text-sm">Error: ${err.toString()}</p>`;
        }
    };

    // --- PROFILE ---
    const loadProfile = async (dataset) => {
        profileContent.innerHTML = '<div class="text-center py-8"><div class="animate-spin inline-block h-6 w-6 border-2 border-emerald-600 border-t-transparent rounded-full"></div><p class="text-zinc-400 text-sm mt-2">Profiling...</p></div>';
        try {
            const request = {
                message: `Profile table ${dataset.name || dataset.id}`,
                userPrompt: `Profile table ${dataset.name || dataset.id}`,
                productId: activeSource?.from === 'product' ? parseInt(activeSource.entity) : 0,
                tenantId: 0,
                sessionId,
                requestType: 'Chat',
                sources: [{ from: activeSource.from, entity: activeSource.entity }]
            };
            const response = await agentConnection.invoke('ProcessUserMessage', request);
            if (response?.chunks) {
                profileContent.innerHTML = '';
                response.chunks.forEach(chunk => {
                    const el = window.renderChunk(chunk);
                    if (el) profileContent.appendChild(el);
                });
                initializeDynamicContent(profileContent);
            } else {
                profileContent.innerHTML = '<p class="text-zinc-400 text-sm">No profile data returned.</p>';
            }
        } catch (err) {
            console.error(err);
            profileContent.innerHTML = `<p class="text-red-500 text-sm">Error: ${err.toString()}</p>`;
        }
    };

    // --- SQL RUNNER ---
    runSqlBtn.addEventListener('click', async () => {
        const sql = sqlEditor.value.trim();
        if (!sql) return;
        runSqlBtn.disabled = true; runSqlBtn.textContent = 'Running...';
        sqlResult.innerHTML = '<div class="text-center py-4"><div class="animate-spin inline-block h-6 w-6 border-2 border-emerald-600 border-t-transparent rounded-full"></div></div>';
        try {
            const result = await dashboardConnection.invoke('ExecuteRawSql', sql, sessionId);
            if (result) {
                renderQueryResult(result, sqlResult, 'Query Result');
            } else {
                sqlResult.innerHTML = '<p class="text-zinc-400 text-sm p-4">No results returned.</p>';
            }
        } catch (err) {
            console.error(err);
            sqlResult.innerHTML = '<p class="text-red-500 text-sm p-4"></p>';
            sqlResult.firstChild.textContent = `Error: ${err.toString()}`; // plain text, never HTML
        } finally {
            runSqlBtn.disabled = false; runSqlBtn.textContent = 'Run Query';
        }
    });

    // --- QUERY RESULT RENDERING ---
    // OutputModel shape: { columns: { total, data: [{ name, type, kind }] }, rows: { total, data: [[...]] } }
    // or it could be a flat QueryModel with executedSql, output: { columns, rows }, executionTimeMs
    const renderQueryResult = (result, container, title) => {
        let columns, rows, executedSql, executionTime;

        if (result.output) {
            columns = (result.output.columns?.data || []).map(c => c.name);
            rows = result.output.rows?.data || [];
            executedSql = result.executedSql || '';
            executionTime = result.executionTimeMs || 0;
        } else if (result.columns?.data) {
            columns = (result.columns.data || []).map(c => c.name);
            rows = result.rows?.data || [];
            executedSql = '';
            executionTime = 0;
        } else {
            columns = Array.isArray(result.columns) ? result.columns : [];
            rows = Array.isArray(result.rows) ? result.rows : [];
            executedSql = result.executedSql || '';
            executionTime = result.executionTimeMs || 0;
        }

        const rowCount = rows.length;
        const chunk = {
            type: 'table',
            title: `${title} (${rowCount} rows${executionTime ? `, ${Math.round(executionTime)}ms` : ''})`,
            data: { columns, rows, executedSql }
        };
        container.innerHTML = '';
        const el = window.renderChunk(chunk);
        if (el) container.appendChild(el);
        initializeDynamicContent(container);
    };

    // --- CHAT (Exploration) ---
    const scrollToBottom = () => requestAnimationFrame(() => { exploreChat.scrollTop = exploreChat.scrollHeight; });

    const displayUserMessage = (message) => {
        const sanitized = message.replace(/</g, '&lt;').replace(/>/g, '&gt;');
        exploreChat.insertAdjacentHTML('beforeend',
            `<article class="message-bubble flex justify-end animate-fade-in">
                <div class="max-w-[70%] bg-zinc-200 text-zinc-900 dark:bg-zinc-700 dark:text-zinc-100 rounded-2xl rounded-tr-md px-4 py-3 shadow-sm text-sm">${sanitized}</div>
            </article>`);
        scrollToBottom();
    };

    const displayAgentMessage = (response) => {
        const bubble = createAgentMessageBubble(response);
        if (bubble) {
            bubble.classList.add('animate-fade-in');
            exploreChat.appendChild(bubble);
            initializeDynamicContent(bubble);
            scrollToBottom();
        }
    };

    const showThinkingIndicator = () => {
        exploreChat.insertAdjacentHTML('beforeend',
            `<article id="thinking-indicator" class="message-bubble flex items-start gap-3 animate-fade-in">
                <div class="bg-emerald-500 text-white rounded-full h-8 w-8 flex items-center justify-center font-bold text-sm flex-shrink-0">VP</div>
                <div class="bg-zinc-50 dark:bg-zinc-800/70 rounded-xl shadow-sm p-4 flex items-center space-x-2">
                    <div class="thinking-dot h-2 w-2 bg-zinc-400 rounded-full"></div>
                    <div class="thinking-dot h-2 w-2 bg-zinc-400 rounded-full"></div>
                    <div class="thinking-dot h-2 w-2 bg-zinc-400 rounded-full"></div>
                </div>
            </article>`);
        scrollToBottom();
    };

    const hideThinkingIndicator = () => document.getElementById('thinking-indicator')?.remove();

    const sendExploreMessage = async (text) => {
        text = text.trim();
        if (!text || !activeSource) {
            if (!activeSource) {
                exploreChat.insertAdjacentHTML('beforeend',
                    `<article class="message-bubble flex items-start gap-3 animate-fade-in">
                        <div class="bg-amber-500 text-white rounded-full h-8 w-8 flex items-center justify-center font-bold text-sm flex-shrink-0">!</div>
                        <div class="bg-amber-50 dark:bg-amber-900/20 rounded-xl shadow-sm p-4 text-amber-700 dark:text-amber-300 text-sm">Please connect to a data source first.</div>
                    </article>`);
                scrollToBottom();
            }
            return;
        }
        exploreInput.value = '';
        displayUserMessage(text);
        showThinkingIndicator();

        try {
            const request = {
                message: text,
                userPrompt: text,
                productId: activeSource.from === 'product' ? parseInt(activeSource.entity) : 0,
                repositoryId: activeSource.from === 'repository' ? activeSource.entity : null,
                tenantId: 0,
                sessionId,
                requestType: 'Chat',
                parentContextId: null,
                sources: [{ from: activeSource.from, entity: activeSource.entity }]
            };
            const response = await agentConnection.invoke('ProcessUserMessage', request);
            hideThinkingIndicator();
            if (response) displayAgentMessage(response);
        } catch (err) {
            hideThinkingIndicator();
            console.error(err);
            exploreChat.insertAdjacentHTML('beforeend',
                `<article class="message-bubble flex items-start gap-3 animate-fade-in">
                    <div class="bg-red-500 text-white rounded-full h-8 w-8 flex items-center justify-center font-bold text-sm flex-shrink-0">!</div>
                    <div class="bg-red-50 dark:bg-red-900/20 rounded-xl shadow-sm p-4 text-red-600 dark:text-red-400 text-sm">${err.toString()}</div>
                </article>`);
            scrollToBottom();
        }
    };

    window.sendExploreMessage = sendExploreMessage;
    window.handleAction = (action) => { if (action?.prompt) sendExploreMessage(action.prompt); };

    // --- EVENT LISTENERS ---
    exploreSend.addEventListener('click', () => sendExploreMessage(exploreInput.value));
    exploreInput.addEventListener('keydown', (e) => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); sendExploreMessage(exploreInput.value); } });

    document.addEventListener('click', (e) => {
        const copyBtn = e.target.closest('.copy-btn');
        if (copyBtn) {
            const selector = copyBtn.getAttribute('data-copy');
            const el = document.querySelector(selector);
            if (el) navigator.clipboard.writeText(el.textContent.trim()).then(() => { copyBtn.textContent = 'Copied'; setTimeout(() => copyBtn.textContent = 'Copy', 1200); });
        }
        const prevBtn = e.target.closest('.dt-prev-page');
        if (prevBtn) dataTableInstances.get(prevBtn.dataset.tableId)?.page('prev');
        const nextBtn = e.target.closest('.dt-next-page');
        if (nextBtn) dataTableInstances.get(nextBtn.dataset.tableId)?.page('next');
    });

    document.addEventListener('change', (e) => {
        const pageSizeSelect = e.target.closest('.dt-page-size');
        if (pageSizeSelect) {
            const inst = dataTableInstances.get(pageSizeSelect.dataset.tableId);
            if (inst) { inst.options.perPage = parseInt(pageSizeSelect.value, 10); inst.update(); }
        }
    });
});
