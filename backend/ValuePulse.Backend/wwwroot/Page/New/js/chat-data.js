'use strict';
// a value inside a '…' JS string in an inline handler (onclick="f('…')"): escaped for JS, then for the HTML attribute
function jsAttr(s) { return String(s ?? '').replace(/[\\'"\n\r\u2028\u2029<>&]/g, (c) => ({ '\\': '\\\\', "'": "\\'", '"': '&quot;', '\n': '\\n', '\r': '\\r', '\u2028': '\\u2028', '\u2029': '\\u2029', '<': '&lt;', '>': '&gt;', '&': '&amp;' })[c]); }

document.addEventListener('DOMContentLoaded', function () {
    // --- DOM ---
    const chatScroll = document.getElementById('chat-scroll');
    const userInput = document.getElementById('user-input');
    const sendBtn = document.getElementById('send-btn');
    const clearChatBtn = document.getElementById('clear-chat-btn');
    const agentStatusText = document.getElementById('agent-status-text');
    const sourceTypeSelect = document.getElementById('source-type');
    const sourceEntitySelect = document.getElementById('source-entity');
    const setSourceBtn = document.getElementById('set-source-btn');
    const activeSourcesDiv = document.getElementById('active-sources');
    const sessionDisplay = document.getElementById('session-display');

    // --- STATE ---
    let sessionId = localStorage.getItem('vp_chat_sessionId') || uuidv4();
    localStorage.setItem('vp_chat_sessionId', sessionId);
    sessionDisplay.textContent = sessionId.substring(0, 20) + '...';

    let activeSources = [];
    let sourcesCache = { product: null, query: null, repository: null };
    let filterCache = {};
    let activeFilterPopup = null;

    // --- SIGNALR ---
    const connection = new signalR.HubConnectionBuilder()
        .withUrl('/hub/agentHub')
        .withAutomaticReconnect()
        .configureLogging(signalR.LogLevel.Information)
        .build();

    async function startConnection() {
        try { await connection.start(); console.log('SignalR Connected.'); }
        catch (err) { console.error('SignalR Error:', err); setTimeout(startConnection, 5000); }
    }
    startConnection();

    connection.on('ReceiveReasoningStep', (message) => {
        agentStatusText.textContent = message;
        agentStatusText.classList.remove('opacity-0');
    });

    connection.on('ReceiveInitialKpis', (response) => {
        console.log('ReceiveInitialKpis:', response);
        displayAgentMessage(response);
    });

    connection.on('ReceiveInPlaceUpdate', (targetMessageId, newContent) => {
        hideThinkingIndicator();
        const el = document.querySelector(`[data-message-id='${targetMessageId}']`);
        if (el) {
            const newBubble = createAgentMessageBubble(newContent);
            el.replaceWith(newBubble);
            initializeDynamicContent(newBubble);
        } else {
            displayAgentMessage(newContent);
        }
        agentStatusText.classList.add('opacity-0');
    });

    connection.onreconnecting(() => { agentStatusText.textContent = 'Reconnecting...'; agentStatusText.classList.remove('opacity-0'); });
    connection.onreconnected(() => { agentStatusText.textContent = 'Reconnected'; setTimeout(() => agentStatusText.classList.add('opacity-0'), 2000); });

    // --- SOURCE MANAGEMENT ---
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
            sourceEntitySelect.innerHTML = '<option value="">Error loading</option>';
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

    setSourceBtn.addEventListener('click', () => {
        const type = sourceTypeSelect.value;
        const entity = sourceEntitySelect.value;
        if (!entity) return;
        if (activeSources.find(s => s.from === type && s.entity === entity)) return;

        const cached = sourcesCache[type];
        const name = cached ? (cached.find(c => c.id === entity)?.name || entity) : entity;
        activeSources.push({ from: type, entity, name });
        renderActiveSources();

        // Reset session for new source context
        sessionId = uuidv4();
        localStorage.setItem('vp_chat_sessionId', sessionId);
        sessionDisplay.textContent = sessionId.substring(0, 20) + '...';
    });

    const renderActiveSources = () => {
        activeSourcesDiv.innerHTML = '';
        activeSources.forEach((src, i) => {
            const colorClass = src.from === 'product' ? 'source-tag-product' : src.from === 'query' ? 'source-tag-query' : 'source-tag-repository';
            const tag = document.createElement('div');
            tag.className = `source-tag ${colorClass} w-full justify-between`;
            tag.innerHTML = `<span class="truncate">${src.name}</span><span class="remove-source text-xs opacity-60 hover:opacity-100 cursor-pointer" data-index="${i}">&times;</span>`;
            activeSourcesDiv.appendChild(tag);
        });
        activeSourcesDiv.querySelectorAll('.remove-source').forEach(btn => {
            btn.addEventListener('click', (e) => {
                e.stopPropagation();
                activeSources.splice(parseInt(e.target.dataset.index), 1);
                renderActiveSources();
            });
        });
    };

    // --- MESSAGE HANDLING ---
    const scrollToBottom = () => requestAnimationFrame(() => { chatScroll.scrollTop = chatScroll.scrollHeight; });

    const handleAction = async (action) => {
        if (!action?.prompt) return;
        displayUserMessage(action.prompt);
        showThinkingIndicator();

        try {
            let response;
            if (action.target === 'kpi') {
                const title = action.prompt.replace('Run KPI: ', '').trim();
                const sql = action.reference;
                const source = activeSources[0];
                const productId = source?.from === 'product' ? parseInt(source.entity) : 0;
                response = await connection.invoke('ExecuteKpiQuery', title, sql, sessionId, productId, 0);
            } else if (action.target === 'sql_assist') {
                const source = activeSources[0];
                const req = {
                    sessionId,
                    repoId: source?.entity || '',
                    userPrompt: action.prompt,
                    currentSql: action.reference || null,
                    source: source ? { from: source.from, entity: source.entity } : null
                };
                response = await connection.invoke('AssistWithSql', req);
            } else {
                const source = activeSources[0];
                const productId = source?.from === 'product' ? parseInt(source.entity) : 0;
                const request = {
                    message: action.prompt,
                    userPrompt: action.prompt,
                    productId,
                    repositoryId: source?.from === 'repository' ? source.entity : null,
                    tenantId: 0,
                    sessionId,
                    requestType: 'Chat',
                    parentContextId: action.parentContextId || null,
                    sources: activeSources.map(s => ({ from: s.from, entity: s.entity }))
                };
                response = await connection.invoke('ProcessUserMessage', request);
            }
            hideThinkingIndicator();
            if (response) displayAgentMessage(response);
        } catch (err) {
            console.error('Error:', err);
            hideThinkingIndicator();
            displayErrorMessage('An error occurred: ' + err.toString());
        } finally {
            agentStatusText.classList.add('opacity-0');
        }
    };
    window.handleAction = handleAction;

    const sendMessage = (text) => {
        text = text.trim();
        if (!text) return;
        userInput.value = '';
        if (activeSources.length === 0) {
            displayErrorMessage('Please select a data source from the sidebar first.');
            return;
        }
        handleAction({ prompt: text });
    };
    window.sendMessage = sendMessage;

    // --- UI ---
    const displayUserMessage = (message) => {
        const sanitized = message.replace(/</g, '&lt;').replace(/>/g, '&gt;');
        chatScroll.insertAdjacentHTML('beforeend',
            `<article class="message-bubble flex justify-end animate-fade-in">
                <div class="max-w-[70%] bg-zinc-200 text-zinc-900 dark:bg-zinc-700 dark:text-zinc-100 rounded-2xl rounded-tr-md px-4 py-3 shadow-sm">${sanitized}</div>
            </article>`);
        scrollToBottom();
    };

    const displayAgentMessage = (response) => {
        const bubble = createAgentMessageBubble(response);
        if (bubble) {
            bubble.classList.add('animate-fade-in');
            chatScroll.appendChild(bubble);
            initializeDynamicContent(bubble);
            scrollToBottom();
        }
    };

    const showThinkingIndicator = () => {
        chatScroll.insertAdjacentHTML('beforeend',
            `<article id="thinking-indicator" class="message-bubble flex items-start gap-3 animate-fade-in">
                <div class="bg-sky-500 text-white rounded-full h-8 w-8 flex items-center justify-center font-bold text-sm flex-shrink-0">VP</div>
                <div class="bg-zinc-50 dark:bg-zinc-800/70 rounded-xl shadow-sm p-4 flex items-center space-x-2">
                    <div class="thinking-dot h-2 w-2 bg-zinc-400 rounded-full"></div>
                    <div class="thinking-dot h-2 w-2 bg-zinc-400 rounded-full"></div>
                    <div class="thinking-dot h-2 w-2 bg-zinc-400 rounded-full"></div>
                </div>
            </article>`);
        scrollToBottom();
    };

    const hideThinkingIndicator = () => document.getElementById('thinking-indicator')?.remove();

    const displayErrorMessage = (message) => {
        chatScroll.insertAdjacentHTML('beforeend',
            `<article class="message-bubble flex items-start gap-3 animate-fade-in">
                <div class="bg-red-500 text-white rounded-full h-8 w-8 flex items-center justify-center font-bold text-sm flex-shrink-0">!</div>
                <div class="bg-red-50 dark:bg-red-900/20 rounded-xl shadow-sm p-4 max-w-xl text-red-600 dark:text-red-400 text-sm"></div>
            </article>`);
        chatScroll.lastElementChild.querySelector('.max-w-xl').textContent = message; // plain text, never HTML
        scrollToBottom();
    };

    const clearChat = () => {
        chatScroll.innerHTML = `<div class="text-center py-16">
            <div class="inline-flex items-center justify-center h-16 w-16 rounded-2xl bg-sky-100 dark:bg-sky-900/30 mb-4">
                <svg class="w-8 h-8 text-sky-600" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="1.5" d="M8 10h.01M12 10h.01M16 10h.01M9 16H5a2 2 0 01-2-2V6a2 2 0 012-2h14a2 2 0 012 2v8a2 2 0 01-2 2h-5l-5 5v-5z" /></svg>
            </div>
            <h2 class="text-xl font-semibold text-zinc-700 dark:text-zinc-200 mb-2">Chat with your data</h2>
            <p class="text-sm text-zinc-400 max-w-md mx-auto">Select a data source from the sidebar, then ask questions about your data.</p>
        </div>`;
        sessionId = uuidv4();
        localStorage.setItem('vp_chat_sessionId', sessionId);
        sessionDisplay.textContent = sessionId.substring(0, 20) + '...';
    };

    // --- FILTER SUPPORT ---
    window.toggleFilterMenu = async (event, columnName, encodedBaseSql, parentContextId) => {
        event.preventDefault(); event.stopPropagation();
        if (activeFilterPopup) { activeFilterPopup.remove(); activeFilterPopup = null; }
        const th = event.currentTarget.closest('th');
        const cacheKey = `${parentContextId}-${columnName}`;
        const popup = document.createElement('div');
        popup.className = 'filter-popup bg-white dark:bg-zinc-800 border border-zinc-200 dark:border-zinc-700 rounded-md shadow-lg p-2 min-w-[150px]';
        popup.onclick = e => e.stopPropagation();
        th.appendChild(popup);
        popup.style.display = 'block';
        activeFilterPopup = popup;
        if (filterCache[cacheKey]) { populateFilterPopup(popup, filterCache[cacheKey], columnName, parentContextId); return; }
        popup.innerHTML = '<div class="text-xs text-center p-2 text-zinc-500">Loading...</div>';
        try {
            const baseSql = atob(encodedBaseSql);
            const values = await connection.invoke('GetFilterValuesForColumn', sessionId, columnName, baseSql);
            filterCache[cacheKey] = values;
            populateFilterPopup(popup, values, columnName, parentContextId);
        } catch (e) { popup.innerHTML = '<div class="text-xs text-center p-2 text-red-500">Error loading values.</div>'; console.error(e); }
    };

    const populateFilterPopup = (popup, values, columnName, parentContextId) => {
        if (values?.length > 0) {
            popup.innerHTML = values.map(v =>
                `<div onclick="applyFilter('${jsAttr(columnName)}', '${jsAttr(String(v))}', '${parentContextId}')" class="text-sm cursor-pointer p-1 rounded hover:bg-zinc-100 dark:hover:bg-zinc-700">${String(v).replace(/</g, '&lt;')}</div>`
            ).join('');
        } else {
            popup.innerHTML = '<div class="text-xs text-center p-2 text-zinc-500">No distinct values found.</div>';
        }
    };

    window.applyFilter = (columnName, value, parentContextId) => {
        if (activeFilterPopup) { activeFilterPopup.remove(); activeFilterPopup = null; }
        handleAction({ prompt: `Filter where "${columnName}" is '${value}'`, parentContextId });
    };

    // --- EVENT LISTENERS ---
    sendBtn.addEventListener('click', () => sendMessage(userInput.value));
    userInput.addEventListener('keydown', (e) => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); sendMessage(userInput.value); } });
    clearChatBtn.addEventListener('click', clearChat);

    document.addEventListener('click', (e) => {
        const copyBtn = e.target.closest('.copy-btn');
        if (copyBtn) {
            const selector = copyBtn.getAttribute('data-copy');
            const el = document.querySelector(selector);
            if (el) navigator.clipboard.writeText(el.textContent.trim()).then(() => { copyBtn.textContent = 'Copied'; setTimeout(() => copyBtn.textContent = 'Copy', 1200); });
        }
        if (activeFilterPopup && !activeFilterPopup.contains(e.target)) { activeFilterPopup.remove(); activeFilterPopup = null; }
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
