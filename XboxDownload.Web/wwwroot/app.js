(() => {
    'use strict';

    const $ = (id) => document.getElementById(id);

    let config = null;
    let activeTab = 'status';
    let lastLogId = 0;
    let logTimer = null;
    let linkTimer = null;
    let statusTimer = null;
    let toastTimer = null;

    // ---------- helpers ----------

    async function api(path, options = {}) {
        const response = await fetch(path, options);
        const text = await response.text();
        let data = {};
        if (text) {
            try {
                data = JSON.parse(text);
            } catch {
                data = { raw: text };
            }
        }

        if (!response.ok) throw new Error(data.error || `HTTP ${response.status}`);
        return data;
    }

    function toast(message, isError = false) {
        const element = $('toast');
        element.textContent = message;
        element.classList.toggle('err', isError);
        element.classList.add('show');
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => element.classList.remove('show'), 2600);
    }

    function readInt(id, fallback) {
        const value = parseInt($(id).value, 10);
        return Number.isFinite(value) ? value : fallback;
    }

    function formatUptime(seconds) {
        const days = Math.floor(seconds / 86400);
        const hours = Math.floor((seconds % 86400) / 3600);
        const minutes = Math.floor((seconds % 3600) / 60);
        if (days > 0) return `${days} 天 ${hours} 小时`;
        if (hours > 0) return `${hours} 小时 ${minutes} 分`;
        return `${minutes} 分 ${seconds % 60} 秒`;
    }

    async function copyText(text) {
        try {
            if (navigator.clipboard && window.isSecureContext) {
                await navigator.clipboard.writeText(text);
            } else {
                const area = document.createElement('textarea');
                area.value = text;
                area.style.position = 'fixed';
                area.style.opacity = '0';
                document.body.appendChild(area);
                area.select();
                document.execCommand('copy');
                area.remove();
            }
            toast('已复制');
        } catch {
            toast('复制失败，请手动选择', true);
        }
    }

    // ---------- tabs ----------

    function initTabs() {
        document.querySelectorAll('.tab').forEach((button) => {
            button.addEventListener('click', async () => {
                const tab = button.dataset.tab;
                activeTab = tab;

                document.querySelectorAll('.tab').forEach((x) => x.classList.toggle('active', x === button));
                document.querySelectorAll('.panel').forEach((panel) => {
                    panel.classList.toggle('active', panel.id === `tab-${tab}`);
                });

                if (tab === 'logs') {
                    startLogPolling();
                } else {
                    stopLogPolling();
                }

                if (tab === 'links') {
                    await loadLinks();
                    startLinkPolling();
                } else {
                    stopLinkPolling();
                }
            });
        });
    }

    // ---------- status ----------

    async function refreshStatus() {
        try {
            const status = await api('/api/status');
            renderStatus(status);
        } catch (error) {
            $('serviceState').textContent = '连接失败';
            $('serviceState').className = 'pill err';
        }
    }

    function renderStatus(status) {
        $('version').textContent = status.version || '1.0.0';
        $('configPath').textContent = status.configPath || '';

        const dns = status.dns || {};
        const http = status.http || {};

        setState($('dnsState'), dns);
        $('dnsSub').textContent = `UDP ${dns.listen || '0.0.0.0'}:${dns.port} · 已处理 ${dns.queries || 0} 次查询`;

        setState($('httpState'), http);
        $('httpSub').textContent = `TCP :${http.port} · 302 ${http.redirects || 0} 次 / ${http.requests || 0} 请求`;

        $('webState').textContent = `:${(status.web || {}).port || 8080}`;
        $('webState').className = '';
        $('webSub').textContent = `已捕获 ${status.links || 0} 条下载链接`;

        $('uptime').textContent = formatUptime(status.uptime || 0);

        const address = dns.answerIp || status.redirectIp || status.detectedIp || '';
        $('dnsAddress').textContent = address || '未检测到可用 IP';

        const running = dns.running || http.running;
        const failed = (dns.error && dns.enabled) || (http.error && http.enabled);
        $('serviceState').textContent = failed ? '部分启动失败' : (running ? '运行中' : '已停止');
        $('serviceState').className = `pill ${failed ? 'err' : running ? 'ok' : ''}`;

        renderHints(status, address);
    }

    function setState(element, service) {
        if (service.running) {
            element.textContent = '运行中';
            element.className = 'ok';
        } else if (service.error) {
            element.textContent = '启动失败';
            element.className = 'err';
        } else {
            element.textContent = service.enabled === false ? '已禁用' : '已停止';
            element.className = 'off';
        }
    }

    function renderHints(status, address) {
        const dns = status.dns || {};
        const http = status.http || {};
        const mode = config ? config.accelerate.xboxMode : 'redirect';
        const parts = [];

        if (dns.error) {
            parts.push(`<div class="box warn-box"><h2>DNS 启动失败</h2><p>${escapeHtml(dns.error)}</p>
                <p class="hint">请确认 53/udp 端口未被占用，或改用 macvlan 给容器独立 IP。</p></div>`);
        }

        if (http.error) {
            parts.push(`<div class="box warn-box"><h2>HTTP 启动失败</h2><p>${escapeHtml(http.error)}</p>
                <p class="hint">80 端口被占用时，可切换到「直连 CDN IP」模式，只保留 DNS。</p></div>`);
        }

        if (!dns.running && !dns.error && dns.enabled === false) {
            parts.push(`<div class="box warn-box"><h2>DNS 服务已禁用</h2>
                <p>设备无法通过本机解析域名，请在「高级设置」中启用后保存。</p></div>`);
        }

        if (mode === 'redirect' && !dns.answerIp) {
            parts.push(`<div class="box warn-box"><h2>未确定跳转 IP</h2>
                <p>容器没有检测到可用的局域网 IPv4。请在「加速配置」中手动填写设备能访问到的本机 IP。</p></div>`);
        }

        if (mode === 'redirect') {
            parts.push(`<div class="box"><h2>当前为 HTTP 跳转模式</h2>
                <p>设备用 <b>${escapeHtml(address || '本机 IP')}</b> 作为 DNS 时，Xbox 的 <code>*.xboxlive.com</code> 会被指向这台机器，再由 80 端口 302 到国内 CDN。请确保设备能访问该 IP 的 80 端口。</p>
                <p class="hint">macvlan 部署：DNS 填容器 IP 即可；bridge 端口映射部署：请把「跳转 IP」改成宿主机局域网 IP，并映射 80 端口。</p></div>`);
        } else {
            parts.push(`<div class="box"><h2>当前为直连 CDN IP 模式</h2>
                <p>仅需 DNS 服务：Xbox 域名会直接解析为你填写的 CDN IP，不依赖 80 端口。</p>
                <p class="hint">需要为 Xbox 全球 CDN 填入可用的 Akamai/国内 CDN IP，否则该组域名会走正常解析。</p></div>`);
        }

        $('modeHint').innerHTML = parts.join('');
    }

    function escapeHtml(text) {
        return String(text).replace(/[&<>"']/g, (character) => ({
            '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
        })[character]);
    }

    // ---------- config ----------

    async function loadConfig() {
        config = await api('/api/config');
        fillForm(config);
    }

    function fillForm(value) {
        const accelerate = value.accelerate || {};
        const dns = value.dns || {};
        const http = value.http || {};
        const web = value.web || {};

        $('xboxMode').value = accelerate.xboxMode === 'direct' ? 'direct' : 'redirect';
        $('redirectIp').value = accelerate.redirectIp || '';
        $('xboxGlobalIp').value = accelerate.xboxGlobalIp || '';
        $('xboxCnIp').value = accelerate.xboxCnIp || '';
        $('xboxAppIp').value = accelerate.xboxAppIp || '';
        $('psIp').value = accelerate.psIp || '';
        $('nsIp').value = accelerate.nsIp || '';
        $('eaIp').value = accelerate.eaIp || '';
        $('battleIp').value = accelerate.battleIp || '';

        $('dnsEnabled').checked = dns.enabled !== false;
        $('dnsPort').value = dns.port || 53;
        $('dnsListen').value = dns.listen || '0.0.0.0';
        $('dnsUpstream').value = dns.upstream || '';

        $('httpEnabled').checked = http.enabled !== false;
        $('httpPort').value = http.port || 80;
        $('uploadPath').value = http.localUploadPath || '';

        $('webPort').value = web.port || 8080;
        $('webPassword').value = web.password || '';

        $('showLinks').checked = value.showDownloadLinks !== false;
        $('filterIpv6').checked = value.filterIpv6 === true;
        $('loggingEnabled').checked = value.logging !== false;
        $('customHosts').value = value.customHosts || '';
    }

    function readForm() {
        return {
            web: {
                port: readInt('webPort', 8080),
                password: $('webPassword').value
            },
            dns: {
                enabled: $('dnsEnabled').checked,
                port: readInt('dnsPort', 53),
                listen: $('dnsListen').value.trim(),
                upstream: $('dnsUpstream').value.trim()
            },
            http: {
                enabled: $('httpEnabled').checked,
                port: readInt('httpPort', 80),
                localUploadPath: $('uploadPath').value.trim()
            },
            accelerate: {
                xboxMode: $('xboxMode').value,
                redirectIp: $('redirectIp').value.trim(),
                xboxGlobalIp: $('xboxGlobalIp').value.trim(),
                xboxCnIp: $('xboxCnIp').value.trim(),
                xboxAppIp: $('xboxAppIp').value.trim(),
                psIp: $('psIp').value.trim(),
                nsIp: $('nsIp').value.trim(),
                eaIp: $('eaIp').value.trim(),
                battleIp: $('battleIp').value.trim()
            },
            customHosts: $('customHosts').value,
            showDownloadLinks: $('showLinks').checked,
            filterIpv6: $('filterIpv6').checked,
            logging: $('loggingEnabled').checked
        };
    }

    async function saveConfig() {
        try {
            const result = await api('/api/config', {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(readForm())
            });

            await loadConfig();
            await refreshStatus();
            toast(result.warning || '配置已保存并应用');
        } catch (error) {
            toast(error.message, true);
        }
    }

    async function serviceAction(action) {
        try {
            await api('/api/service', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ action })
            });

            toast(action === 'stop' ? '服务已停止' : '服务已启动');
            setTimeout(refreshStatus, 300);
        } catch (error) {
            toast(error.message, true);
        }
    }

    // ---------- logs ----------

    function startLogPolling() {
        stopLogPolling();
        pollLogs();
        logTimer = setInterval(pollLogs, 2000);
    }

    function stopLogPolling() {
        if (logTimer) clearInterval(logTimer);
        logTimer = null;
    }

    async function pollLogs() {
        try {
            const data = await api(`/api/logs?after=${lastLogId}`);
            appendLogs(data.items || []);
            lastLogId = data.lastId || lastLogId;
        } catch {
            // ignore transient errors
        }
    }

    function appendLogs(items) {
        const list = $('logList');
        for (const item of items) {
            const row = document.createElement('div');
            row.className = 'log-row';

            const time = document.createElement('span');
            time.className = 'log-time';
            time.textContent = item.time;

            const category = document.createElement('span');
            category.className = `log-cat${item.category === 'DNS' && item.message.includes('失败') ? ' err' : ''}`;
            category.textContent = item.category;

            const message = document.createElement('span');
            message.className = 'log-msg';
            message.textContent = item.message;

            const client = document.createElement('span');
            client.className = 'log-client';
            client.textContent = item.client || '';

            row.append(time, category, message, client);
            list.appendChild(row);
        }

        while (list.childElementCount > 400) list.removeChild(list.firstChild);

        if ($('autoScroll').checked) list.scrollTop = list.scrollHeight;
    }

    async function clearLogs() {
        try {
            await api('/api/logs', { method: 'DELETE' });
            $('logList').replaceChildren();
            lastLogId = 0;
            toast('日志已清空');
        } catch (error) {
            toast(error.message, true);
        }
    }

    // ---------- links ----------

    function startLinkPolling() {
        stopLinkPolling();
        linkTimer = setInterval(loadLinks, 5000);
    }

    function stopLinkPolling() {
        if (linkTimer) clearInterval(linkTimer);
        linkTimer = null;
    }

    async function loadLinks() {
        try {
            const data = await api('/api/links');
            renderLinks(data.items || []);
        } catch {
            // ignore transient errors
        }
    }

    function renderLinks(items) {
        const body = $('linkList');
        body.replaceChildren();

        if (items.length === 0) {
            const row = document.createElement('tr');
            const cell = document.createElement('td');
            cell.colSpan = 4;
            cell.className = 'empty';
            cell.textContent = '暂无下载链接，在 Xbox 上开始下载后会出现在这里';
            row.appendChild(cell);
            body.appendChild(row);
            return;
        }

        for (const item of items) {
            const row = document.createElement('tr');

            const url = document.createElement('td');
            url.className = 'url';
            url.textContent = item.url;

            const hits = document.createElement('td');
            hits.textContent = item.hits;

            const firstSeen = document.createElement('td');
            firstSeen.textContent = item.firstSeen;

            const actions = document.createElement('td');
            actions.className = 'actions';
            const button = document.createElement('button');
            button.className = 'btn ghost';
            button.textContent = '复制';
            button.addEventListener('click', () => copyText(item.url));
            actions.appendChild(button);

            row.append(url, hits, firstSeen, actions);
            body.appendChild(row);
        }
    }

    async function clearLinks() {
        try {
            await api('/api/links', { method: 'DELETE' });
            await loadLinks();
            toast('下载链接已清空');
        } catch (error) {
            toast(error.message, true);
        }
    }

    // ---------- init ----------

    async function init() {
        initTabs();

        $('btnSave').addEventListener('click', saveConfig);
        $('btnStart').addEventListener('click', () => serviceAction('start'));
        $('btnStop').addEventListener('click', () => serviceAction('stop'));
        $('btnRestart').addEventListener('click', () => serviceAction('restart'));
        $('btnClearLogs').addEventListener('click', clearLogs);
        $('btnClearLinks').addEventListener('click', clearLinks);

        document.addEventListener('click', (event) => {
            const button = event.target.closest('[data-copy-target]');
            if (!button) return;
            const target = $(button.dataset.copyTarget);
            if (target) copyText(target.textContent.trim());
        });

        try {
            await loadConfig();
        } catch (error) {
            toast(`读取配置失败：${error.message}`, true);
        }

        await refreshStatus();
        statusTimer = setInterval(refreshStatus, 3000);
    }

    document.addEventListener('DOMContentLoaded', init);
})();
