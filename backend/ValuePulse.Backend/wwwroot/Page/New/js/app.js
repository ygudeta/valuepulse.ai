// --- START OF COMPLETE app.js ---

'use strict';
// a value inside a '…' JS string in an inline handler (onclick="f('…')"): escaped for JS, then for the HTML attribute
function jsAttr(s) { return String(s ?? '').replace(/[\\'"\n\r\u2028\u2029<>&]/g, (c) => ({ '\\': '\\\\', "'": "\\'", '"': '&quot;', '\n': '\\n', '\r': '\\r', '\u2028': '\\u2028', '\u2029': '\\u2029', '<': '&lt;', '>': '&gt;', '&': '&amp;' })[c]); }
document.addEventListener('DOMContentLoaded', function () {
    // --- UTILITY FUNCTIONS ---
    const scrollToBottom = () => { requestAnimationFrame(() => { chatScroll.scrollTop = chatScroll.scrollHeight; }); };

    // --- STATE MANAGEMENT ---
    const chatScroll = document.getElementById('chat-scroll');
    const chatContainer = document.getElementById('chat-scroll');
    const userInput = document.getElementById('user-input');
    const sendBtn = document.getElementById('send-btn');
    const agentStatusText = document.getElementById('agent-status-text');
    const filterCache = {};
    let activeFilterPopup = null;
    let sessionId = localStorage.getItem("datanew_sessionId") || uuidv4(); // uuidv4 is from components.js
    localStorage.setItem("datanew_sessionId", sessionId);

    // --- Hardcoded values from your Hub for consistency ---
    //const productId = 135; bookings
    const productId = 189;
    const tenantId = 6;

    // --- SIGNALR CONNECTION ---
    const connection = new signalR.HubConnectionBuilder()
        .withUrl(`/hub/agentHub?productId=${productId}`) // Ensure your productId is correct
        .configureLogging(signalR.LogLevel.Information)
        .build();
    async function startConnection() {
        try {
            await connection.start();
            console.log("SignalR Connected.");
        } catch (err) {
            console.error("SignalR Connection Error: ", err);
            setTimeout(startConnection, 5000);
        }
    }
    startConnection();

    connection.on("ReceiveReasoningStep", (message) => {
        agentStatusText.textContent = message;
        agentStatusText.classList.remove('opacity-0');
    });

    // [MODIFIED] This handler now correctly receives the 'Conversation' object and uses the standard display function.
    connection.on("ReceiveInitialKpis", (response) => {
        console.log("Raw initial response from hub:", response);
        displayAgentMessage(response);
    });

    connection.on("ReceiveInPlaceUpdate", (targetMessageId, newContent) => {
        hideThinkingIndicator();
        const elementToReplace = document.querySelector(`[data-message-id='${targetMessageId}']`);
        if (elementToReplace) {
            const newBubble = createAgentMessageBubble(newContent); // From components.js
            elementToReplace.replaceWith(newBubble);
            initializeDynamicContent(newBubble); // From initializers.js
        } else {
            displayAgentMessage(newContent);
        }
        agentStatusText.classList.add('opacity-0');
    });

    // --- THEME TOGGLE ---
    // This entire section remains unchanged.
    (function setupTheme() {
        const themeToggle = document.getElementById('themeToggle');
        const lightIcon = document.getElementById('theme-icon-light');
        const darkIcon = document.getElementById('theme-icon-dark');
        const root = document.documentElement;
        const applyTheme = (theme) => {
            const isDark = theme === 'dark';
            root.classList.toggle('dark', isDark);
            lightIcon.style.display = isDark ? 'none' : 'block';
            darkIcon.style.display = isDark ? 'block' : 'none';
            activeCharts.forEach(chart => chart.dispose()); // activeCharts from initializers.js
            activeCharts.clear();
            document.querySelectorAll('.echart-init').forEach(el => initializeChart(el)); // initializeChart from initializers.js
        };
        themeToggle.addEventListener('click', () => {
            const newTheme = root.classList.contains('dark') ? 'light' : 'dark';
            localStorage.setItem('theme', newTheme);
            applyTheme(newTheme);
        });
        const savedTheme = localStorage.getItem('theme');
        const prefersDark = window.matchMedia('(prefers-color-scheme: dark)').matches;
        applyTheme(savedTheme || (prefersDark ? 'dark' : 'light'));
    })();

    // --- [NEW] ACTION & MESSAGE SENDING LOGIC ---

    /**
     * Global action handler. This function routes actions from buttons and cards.
     * @param {object} action The action object from the backend DTO.
     */
    const handleAction = async (action) => {
        if (!action || !action.prompt) return;

        // Display the user's intent in the chat window.
        displayUserMessage(action.prompt);
        showThinkingIndicator();

        try {
            let response;
            // If the target is 'kpi', call the specific hub method.
            if (action.target === 'kpi') {
                const title = action.prompt.replace('Run KPI: ', '').trim();
                const sql = action.reference; // The SQL is now in the 'reference' property.
                console.log(`Invoking ExecuteKpiQuery with Title: ${title}`);
                response = await connection.invoke("ExecuteKpiQuery", title, sql, sessionId, productId, tenantId);
                console.log("Raw 'ExecuteKpiQuery' response from hub:", response);
            } else {
                // Otherwise, use the general message processor.
                const request = { message: action.prompt, productId, tenantId, sessionId, parentContextId: null };
                console.log("Invoking ProcessUserMessage with request:", request);
                response = await connection.invoke("ProcessUserMessage", request);
                console.log("Raw 'ProcessUserMessage' response from hub:", response);
            }
            hideThinkingIndicator();
            if (response) {
                displayAgentMessage(response);
            }
        } catch (err) {
            console.error("Error handling action:", err);
            hideThinkingIndicator();
            displayErrorMessage("An error occurred. Please check the console for details.");
        } finally {
            agentStatusText.classList.add('opacity-0');
        }
    };
    window.handleAction = handleAction;

    /**
     * [MODIFIED] Simplified function for sending text from the input box.
     * It now delegates to the new handleAction function.
     */
    const sendMessage = (messageText) => {
        const text = messageText.trim();
        if (!text) return;
        userInput.value = "";
        // Package the raw text as a standard action object and send it to the handler.
        handleAction({ prompt: text });
    };
    window.sendMessage = sendMessage;

    // --- UI DISPLAY FUNCTIONS ---
    // These functions remain unchanged.
    const displayUserMessage = (message) => {
        const sanitizedMessage = message.replace(/</g, "&lt;").replace(/>/g, "&gt;");
        const messageHtml = `<article class="message-bubble flex justify-end"><div class="max-w-[70%] bg-zinc-200 text-zinc-900 dark:bg-zinc-700 dark:text-zinc-100 rounded-2xl rounded-tr-md px-4 py-3 shadow-sm">${sanitizedMessage}</div></article>`;
        chatContainer.insertAdjacentHTML("beforeend", messageHtml);
        scrollToBottom();
    };

    const displayAgentMessage = (response) => {
        const bubble = createAgentMessageBubble(response); // From components.js
        if (bubble) {
            chatContainer.appendChild(bubble);
            initializeDynamicContent(bubble); // From initializers.js
            scrollToBottom();
        }
    };

    // [REMOVED] The displayInitialKpis function is now obsolete. displayAgentMessage handles everything.

    // --- INTERACTIVE UI HANDLERS ---
    // These functions remain unchanged.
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
        popup.innerHTML = `<div class="text-xs text-center p-2 text-zinc-500">Loading...</div>`;
        try {
            const values = await connection.invoke("GetFilterValuesForColumn", sessionId, columnName, encodedBaseSql);
            filterCache[cacheKey] = values;
            populateFilterPopup(popup, values, columnName, parentContextId);
        } catch (e) {
            popup.innerHTML = `<div class="text-xs text-center p-2 text-red-500">Error loading values.</div>`; console.error(e);
        }
    };
    const populateFilterPopup = (popup, values, columnName, parentContextId) => {
        if (values && values.length > 0) {
            popup.innerHTML = values.map(v => `<div onclick="applyFilter('${jsAttr(columnName)}', '${jsAttr(String(v))}', '${parentContextId}')" class="text-sm cursor-pointer p-1 rounded hover:bg-zinc-100 dark:hover:bg-zinc-700">${String(v).replace(/</g, "&lt;")}</div>`).join('');
        } else {
            popup.innerHTML = `<div class="text-xs text-center p-2 text-zinc-500">No distinct values found.</div>`;
        }
    };
    window.applyFilter = (columnName, value, parentContextId) => {
        if (activeFilterPopup) { activeFilterPopup.remove(); activeFilterPopup = null; }
        const messageForPlanner = `Filter where "${columnName}" is '${value}'`;
        // Use the new handleAction system for filters too for consistency.
        handleAction({ prompt: messageForPlanner, parentContextId: parentContextId });
    };

    // --- INDICATORS & ERROR HANDLING ---
    // These functions remain unchanged.
    const showThinkingIndicator = () => {
        const indicatorHtml = `<article id="thinking-indicator" class="message-bubble flex items-start gap-3"><div class="bg-sky-500 text-white rounded-full h-8 w-8 flex items-center justify-center font-bold text-sm flex-shrink-0">VP</div><div class="bg-zinc-50 dark:bg-zinc-800/70 rounded-xl2 shadow-soft p-4 flex items-center space-x-2"><div class="thinking-dot h-2 w-2 bg-zinc-400 rounded-full"></div><div class="thinking-dot h-2 w-2 bg-zinc-400 rounded-full"></div><div class="thinking-dot h-2 w-2 bg-zinc-400 rounded-full"></div></div></article>`;
        chatContainer.insertAdjacentHTML("beforeend", indicatorHtml);
        scrollToBottom();
    };
    const hideThinkingIndicator = () => document.getElementById("thinking-indicator")?.remove();
    const displayErrorMessage = (message) => {
        const errorHtml = `<article class="message-bubble agent-message-container flex items-start gap-3"><div class="bg-red-500 text-white rounded-full h-8 w-8 flex items-center justify-center font-bold text-sm flex-shrink-0">!</div><div class="bg-red-50 dark:bg-red-900/20 rounded-xl2 shadow-soft p-4 max-w-xl text-red-600 dark:text-red-400">${message}</div></article>`;
        chatContainer.insertAdjacentHTML("beforeend", errorHtml);
        scrollToBottom();
    };

    // --- GLOBAL EVENT LISTENERS ---
    sendBtn.addEventListener("click", () => sendMessage(userInput.value));
    userInput.addEventListener("keydown", (e) => { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); sendMessage(userInput.value); } });

    // [MODIFIED] The specific handler for '.run-kpi-btn' has been removed as it is now obsolete.
    document.addEventListener('click', (e) => {
        const copyBtn = e.target.closest('.copy-btn');
        if (copyBtn) {
            const selector = copyBtn.getAttribute('data-copy');
            const el = document.querySelector(selector);
            if (el) { navigator.clipboard.writeText(el.textContent.trim()).then(() => { copyBtn.textContent = 'Copied'; setTimeout(() => { copyBtn.textContent = 'Copy'; }, 1200); }); }
        }
        const accordionHeader = e.target.closest('.accordion-header');
        if (accordionHeader) {
            accordionHeader.nextElementSibling.classList.toggle('open');
            accordionHeader.querySelector('.accordion-arrow').classList.toggle('rotated');
        }
        if (activeFilterPopup && !activeFilterPopup.contains(e.target)) {
            activeFilterPopup.remove(); activeFilterPopup = null;
        }
        const prevBtn = e.target.closest('.dt-prev-page');
        if (prevBtn) { dataTableInstances.get(prevBtn.dataset.tableId)?.page('prev'); } // dataTableInstances from initializers.js
        const nextBtn = e.target.closest('.dt-next-page');
        if (nextBtn) { dataTableInstances.get(nextBtn.dataset.tableId)?.page('next'); } // dataTableInstances from initializers.js
    });

    // The rest of the event listeners remain unchanged.
    document.addEventListener('change', (e) => {
        const pageSizeSelect = e.target.closest('.dt-page-size');
        if (pageSizeSelect) {
            const instance = dataTableInstances.get(pageSizeSelect.dataset.tableId); // dataTableInstances from initializers.js
            if (instance) { instance.options.perPage = parseInt(pageSizeSelect.value, 10); instance.update(); }
        }
    });

    document.addEventListener("click", function (e) {
        const card = e.target.closest(".dashboard-card");
        if (card && !card.classList.contains("expanded")) {
            document.querySelectorAll(".dashboard-card.expanded").forEach(c => c.classList.remove("expanded"));
            card.classList.add("expanded");
        }
        if (e.target.classList.contains("close-btn")) {
            e.stopPropagation();
            const expanded = e.target.closest(".dashboard-card");
            if (expanded) {
                expanded.classList.remove("expanded");
            }
        }
    });

});