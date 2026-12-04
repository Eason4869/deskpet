using System;

namespace Dafeiyu
{
    internal static class DeepSeekWebPage
    {
        internal const string Origin="https://chat.deepseek.com";
        private const string TopicPrefix="/a/chat/s/";

        internal static bool IsOfficial(Uri address)
        {
            return address!=null && address.IsAbsoluteUri && address.Scheme==Uri.UriSchemeHttps &&
                address.IdnHost=="chat.deepseek.com" && address.IsDefaultPort && address.UserInfo.Length==0;
        }

        internal static bool IsTopic(string path)
        {
            Guid id;
            return path!=null && path.Length==TopicPrefix.Length+36 && path.StartsWith(TopicPrefix,StringComparison.Ordinal) &&
                Guid.TryParseExact(path.Substring(TopicPrefix.Length),"D",out id) && path==TopicPrefix+id.ToString("D");
        }

        internal static string Path(string source)
        {
            Uri address;
            return Uri.TryCreate(source,UriKind.Absolute,out address) && IsOfficial(address) &&
                address.Query.Length==0 && address.Fragment.Length==0 ? address.AbsolutePath : null;
        }

        internal static bool IsFresh(string path)
        { return path=="/" || path=="/a/chat" || path=="/a/chat/"; }

        internal static bool IsSignIn(string path)
        { return path=="/sign_in" || path=="/sign_in/" || path=="/a/sign_in" || path=="/a/sign_in/"; }

        internal static string Invoke(string action)
        {
            return "(() => { if (location.origin !== '"+Origin+"') return null; " +
                "const bridge = window.__deskPetDeepSeek || (window.__deskPetDeepSeek = " + Script + "); return bridge." + action + "; })()";
        }

        private const string Script = @"(() => {
            const origin = 'https://chat.deepseek.com';
            const topicPattern = /^\/a\/chat\/s\/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
            const freshPaths = ['/', '/a/chat', '/a/chat/'];
            const visible = element => element.getClientRects().length !== 0;
            const path = () => location.origin === origin && !location.search && !location.hash ? location.pathname : '';
            const topic = () => topicPattern.test(path()) ? path() : '';
            function* topicLinks() {
                for (const link of document.querySelectorAll('a[href]')) {
                    let address;
                    try { address = new URL(link.getAttribute('href'), origin); } catch { continue; }
                    if (address.origin === origin && !address.username && !address.password && topicPattern.test(address.pathname))
                        yield [address.pathname, link];
                }
            }
            function composer() {
                const named = Array.from(document.querySelectorAll('textarea#chat-input')).find(visible);
                if (named) return named;
                const candidates = Array.from(document.querySelectorAll('textarea')).filter(element =>
                    visible(element) && !element.closest('[role=dialog], [aria-modal=true]'));
                return candidates.length === 1 ? candidates[0] : null;
            }
            const signedOut = () => Boolean(location.origin === origin &&
                (/^\/(a\/)?sign_in\/?$/.test(location.pathname) ||
                Array.from(document.querySelectorAll('input[type=password], a[href^=""/sign_in""], a[href^=""/a/sign_in""]')).some(visible) ||
                control(/^(sign in|log in|登录|登入|登陆|登录\s*\/\s*注册)$/i)));
            const signedIn = () => Boolean((topic() || freshPaths.includes(path())) && composer() && !signedOut());
            const answers = () => Array.from(document.querySelectorAll('.ds-markdown')).filter(element =>
                visible(element) && !element.closest('.ds-think-content, [data-testid*=reasoning], textarea') &&
                !element.parentElement?.closest('.ds-markdown'));
            const userSelectors = '[data-message-author-role=user], [data-role=user], [data-testid^=user-message], .ds-user-message, .fbb737a4';
            const userMessages = () => Array.from(document.querySelectorAll(userSelectors)).filter(element =>
                visible(element) && textOf(element) && !(element.parentElement && element.parentElement.closest(userSelectors)));
            const textOf = element => (element.innerText || '').replace(/\r\n/g, '\n').replace(/\u00a0/g, ' ').trim();
            const follows = (earlier, later) => (earlier.compareDocumentPosition(later) & 5) === 4;
            const row = element => element.closest('[data-virtual-list-item-key]');
            const rowKey = element => row(element)?.getAttribute('data-virtual-list-item-key');
            const rowKeys = elements => new Set(elements.map(rowKey).filter(Boolean));
            function rowSequence(key) {
                if (!/^\d+$/.test(key || '')) return null;
                const sequence = Number(key);
                return Number.isSafeInteger(sequence) ? sequence : null;
            }
            // The site's CSS can change. Use visible exact text, outside controls and assistant text, if role markers are absent.
            function exactText(text) {
                if (!document.body) return [];
                const transcript = document.querySelector('.ds-virtual-list-visible-items') || document.body;
                const walker = document.createTreeWalker(transcript, NodeFilter.SHOW_TEXT);
                const matching = new Set();
                let node;
                for (let index = 0; index < 20000 && (node = walker.nextNode()); index++) {
                    let element = node.parentElement;
                    for (let depth = 0; depth < 3 && element; depth++, element = element.parentElement) {
                        if (element.closest('nav, aside, header, footer, button, [role=button], a, textarea, input, [contenteditable], .ds-markdown, .ds-think-content')) break;
                        if (visible(element) && textOf(element) === text) { matching.add(element); break; }
                    }
                }
                return Array.from(matching);
            }
            const control = (pattern, scope = document) => Array.from(scope.querySelectorAll('button, [role=button]')).find(button =>
                visible(button) && !button.disabled && button.getAttribute('aria-disabled') !== 'true' &&
                (['aria-label', 'title', 'data-testid'].some(attribute => pattern.test(button.getAttribute(attribute) || '')) ||
                    pattern.test(textOf(button))));
            function stopButton() {
                const labeled = control(/^(stop|stop generating|stop generation|stop-generating|stop-response|停止|停止生成|停止回答)$/i);
                if (labeled) return labeled;
                const toolbar = composer()?.parentElement?.parentElement?.parentElement;
                // The current site renders its stop square without an accessible label.
                return toolbar && Array.from(toolbar.querySelectorAll('button, [role=button]')).find(button =>
                    visible(button) && !button.disabled && button.getAttribute('aria-disabled') !== 'true' &&
                    button.matches('.ds-button--circle') && button.querySelector('svg path[d^=""M2 4.88C2 3.68009 2 3.08013 2.30557 ""]'));
            }
            const finished = element => {
                const message = element && element.closest('.ds-message, [data-message-id], [data-testid*=assistant-message]');
                return Boolean((message && control(/^(regenerate|retry|regenerate-response|重新生成|重新回答|重试)$/i, message)) ||
                    (element && row(element) && control(/^(quota used this turn|本轮消耗额度)$/i, row(element))));
            };
            const backtick = String.fromCharCode(96);
            const markdownBlock = text => text ? '\n\n' + text + '\n\n' : '';
            function markdownChildren(element) {
                let text = '';
                for (const child of element.childNodes) {
                    const fragment = markdownNode(child);
                    if (text.endsWith('\n\n') && !fragment.trim()) continue;
                    text += text.endsWith('\n\n') && fragment.startsWith('\n\n') ? fragment.slice(2) : fragment;
                }
                return text;
            }
            function markdownNode(node) {
                if (node.nodeType === 3) return node.nodeValue.replace(/\s+/g, ' ')
                    .replace(/[\\*_[\]~<>#]/g, '\\$&').replaceAll(backtick, '\\' + backtick);
                if (node.nodeType !== 1 || node.hidden || node.getAttribute('aria-hidden') === 'true' ||
                    node.getAttribute('role') === 'button') return '';
                const tag = node.localName;
                if (['button', 'script', 'style', 'svg'].includes(tag)) return '';
                if (tag === 'br') return '  \n';
                if (tag === 'pre' || tag === 'code') {
                    const code = tag === 'pre' ? Array.from(node.children).find(child => child.localName === 'code') || node : node;
                    const text = code.textContent.replace(/\r\n/g, '\n').replace(/\n$/, '');
                    const longest = (text.match(/\x60+/g) || []).reduce((length, ticks) => Math.max(length, ticks.length), 0);
                    const fence = backtick.repeat(Math.max(tag === 'pre' ? 3 : 1, longest + 1));
                    if (tag === 'pre') {
                        const language = (code.getAttribute('class') || '').match(/(?:^|\s)language-([\w+#.-]+)/)?.[1] || '';
                        return markdownBlock(fence + language + '\n' + text + '\n' + fence);
                    }
                    const pad = text.startsWith(backtick) || text.endsWith(backtick) || /^\s|\s$/.test(text) ? ' ' : '';
                    return text ? fence + pad + text + pad + fence : '';
                }
                if (tag === 'table') {
                    const rows = Array.from(node.children).flatMap(child => child.localName === 'tr' ? [child] :
                        Array.from(child.children).filter(row => row.localName === 'tr'));
                    const cells = rows.map(row => Array.from(row.children).filter(cell => cell.localName === 'th' || cell.localName === 'td'));
                    const width = cells.reduce((maximum, row) => Math.max(maximum, row.length), 0);
                    if (!width) return '';
                    const header = cells[0].some(cell => cell.localName === 'th') ? cells.shift() : [];
                    const format = row => '| ' + Array.from({length: width}, (_, index) => row[index] ?
                        markdownChildren(row[index]).trim().replace(/\s*\n\s*/g, ' ').replace(/\|/g, '\\|') : '').join(' | ') + ' |';
                    return markdownBlock([format(header), '| ' + Array(width).fill('---').join(' | ') + ' |',
                        ...cells.map(format)].join('\n'));
                }
                if (tag === 'ul' || tag === 'ol') {
                    let number = Number(node.getAttribute('start') ?? 1);
                    const items = Array.from(node.children).filter(child => child.localName === 'li').map(child => {
                        const prefix = tag === 'ol' ? (number++) + '. ' : '- ';
                        return prefix + markdownChildren(child).trim().replace(/\n/g, '\n' + ' '.repeat(prefix.length));
                    });
                    return markdownBlock(items.join('\n'));
                }
                const content = markdownChildren(node);
                if (tag === 'a') {
                    try {
                        const href = node.getAttribute('href');
                        const address = new URL(href || '', location.href || origin);
                        if (href && /^https?:$/.test(address.protocol) && !address.username && !address.password)
                            return '[' + content.trim() + '](<' + address.href + '>)';
                    } catch {}
                }
                if (tag === 'p' || tag === 'div') return markdownBlock(content.trim());
                if (/^h[1-6]$/.test(tag)) return markdownBlock('#'.repeat(Number(tag[1])) + ' ' + content.trim());
                if (tag === 'blockquote') return markdownBlock(content.trim().split('\n').map(line => '> ' + line).join('\n'));
                if (tag === 'strong' && content.trim()) return '**' + content.trim() + '**';
                if (tag === 'em' && content.trim()) return '*' + content.trim() + '*';
                return content;
            }
            let active = null;
            const invalid = id => ({valid: false, tracked: active?.id === id, signedIn: signedIn(), signedOut: signedOut(),
                topic: active?.id === id && active.topic === topic() ? active.topic : '', text: '', busy: false, finished: false});

            function stopObserving(state) {
                if (state.observer) {
                    state.observer.disconnect();
                    clearTimeout(state.observerTimeout);
                    state.observer = null;
                }
            }

            function submittedUser(current = answers()) {
                const users = userMessages();
                if (!active.expectedTopic && users.length > 1) return null;
                const earlier = current.findLast(answer => active.baseline.has(answer) || active.answerKeys.has(rowKey(answer)));
                const matches = user => {
                    const key = rowKey(user);
                    if (textOf(user) !== active.prompt || active.oldUsers.has(user) || active.userKeys.has(key)) return false;
                    const sequence = rowSequence(key);
                    const ordered = active.expectedTopic && active.lastSequence >= 0 && sequence !== null;
                    if (ordered && sequence <= active.lastSequence) return false;
                    if (earlier) return follows(earlier, user);
                    // The site virtualizes old rows. If all previous answers moved out of view,
                    // require a newer sequence or a previously verified submitted row.
                    return !active.expectedTopic || ordered || active.boundUser === user ||
                        Boolean(key && key === active.boundUserKey);
                };
                const user = users.findLast(matches) || exactText(active.prompt).findLast(matches);
                if (user && active.expectedTopic) {
                    active.boundUser = user;
                    active.boundUserKey = rowKey(user);
                }
                return user || null;
            }

            function inspectBound(state) {
                if (active === state && topic() === state.expectedTopic && signedIn() && !composer().value.trim() &&
                    stopButton() && submittedUser()) state.sawStop = true;
            }

            function inspectFresh(state) {
                if (active !== state || state.rejected || !signedIn()) return;
                const current = topic();
                if (current && (state.previousTopics.has(current) || (state.candidate && state.candidate !== current))) {
                    state.rejected = true;
                    stopObserving(state);
                    return;
                }
                if (current) state.candidate = current;
                if (composer().value.trim()) return;
                const user = submittedUser();
                if (!user) return;
                const userKey = rowKey(user);
                if (state.freshUser && user !== state.freshUser) {
                    if (!current || state.topic !== current || !userKey || userKey !== state.freshUserKey) {
                        state.rejected = true;
                        stopObserving(state);
                        return;
                    }
                    state.freshUser = user;
                }
                const emptyTurn = !answers().some(answer => follows(user,answer) && textOf(answer));
                if (!current) {
                    if (freshPaths.includes(path()) && emptyTurn) {
                        state.freshUser = user;
                        state.freshUserKey = userKey;
                    }
                    return;
                }
                const generating = Boolean(stopButton());
                // Matching text alone can also occur in an old topic. Require the same live empty turn
                // as on the new-chat page, or observe generation for the newly rendered user row.
                if (generating || (state.freshUser === user && emptyTurn)) {
                    state.topic = current;
                    state.freshUser = user;
                    state.freshUserKey = userKey;
                }
                if (state.topic === current && state.freshUser === user) state.sawStop = state.sawStop || generating;
            }

            function match(id) {
                if (!active || active.id !== id || !signedIn()) return false;
                if (!active.expectedTopic) inspectFresh(active);
                if (active.rejected) return false;
                if (active.topic) return topic() === active.topic;
                return Boolean(topic() || freshPaths.includes(path()));
            }

            return {
                probe() { return {signedIn: signedIn(), signedOut: signedOut(), busy: Boolean(stopButton()), path: path(),
                    hasHistory: answers().some(answer => answer.innerText.trim())}; },

                title(expectedTopic) {
                    if (!signedIn() || !topicPattern.test(expectedTopic)) return '';
                    for (const [linked, link] of topicLinks()) {
                        if (linked !== expectedTopic || link.closest('.ds-markdown, [data-virtual-list-item-key]')) continue;
                        const label = link.querySelector(':scope > .c08e6e93');
                        if (!label && !link.closest('nav, aside, [role=navigation]')) continue;
                        const title = textOf(label || link).replace(/\s+/g, ' ');
                        if (title && !/^(deepseek|untitled|new chat|new conversation|新对话|新建对话|新会话|新建会话)$/i.test(title))
                            return title.slice(0, 80);
                    }
                    return '';
                },

                start(id, expectedTopic, text) {
                    if (!signedIn()) return 'unavailable';
                    if (expectedTopic ? topic() !== expectedTopic : !freshPaths.includes(path())) return 'wrong-topic';
                    const box = composer();
                    if (box.disabled || box.readOnly) return 'unavailable';
                    if (stopButton()) return 'busy';
                    if (box.value.trim()) return 'draft';
                    const baseline = answers();
                    if (!expectedTopic && baseline.length !== 0) return 'wrong-topic';
                    if (expectedTopic && !baseline.some(answer => answer.innerText.trim())) return 'wrong-topic';
                    const prompt = text.replace(/\r\n/g, '\n').replace(/\u00a0/g, ' ').trim();
                    const oldUsers = [...userMessages(), ...exactText(prompt)];
                    if (active) stopObserving(active);
                    const userKeys = rowKeys(oldUsers);
                    const answerKeys = rowKeys(baseline);
                    const lastSequence = Math.max(-1, ...[...userKeys, ...answerKeys].map(rowSequence).filter(value => value !== null));
                    active = {id, topic: expectedTopic, expectedTopic, prompt, oldUsers: new Set(oldUsers),
                        userKeys, baseline: new Set(baseline), answerKeys, lastSequence};
                    const state = active;
                    if (!expectedTopic) state.previousTopics = new Set(Array.from(topicLinks(), pair => pair[0]));
                    const inspect = expectedTopic ? inspectBound : inspectFresh;
                    state.observer = new MutationObserver(() => inspect(state));
                    state.observer.observe(document.body, {subtree: true, childList: true, characterData: true, attributes: true,
                        attributeFilter: ['aria-label', 'title', 'data-testid', 'disabled', 'aria-disabled', 'class', 'd']});
                    state.observerTimeout = setTimeout(() => stopObserving(state), 180000);
                    box.focus();
                    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(box, text);
                    box.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: text }));
                    const send = control(/^(send|send message|send-message|发送|发送消息)$/i);
                    if (send) send.click();
                    else box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', keyCode: 13, which: 13, bubbles: true, cancelable: true }));
                    inspect(state);
                    return 'sent';
                },

                read(id) {
                    if (!match(id)) return invalid(id);
                    const current = answers();
                    const generating = Boolean(stopButton());
                    const user = active.topic && !composer().value.trim() ? submittedUser(current) : null;
                    const fresh = user ? current.filter(reply => follows(user, reply) &&
                        !active.baseline.has(reply) && !active.answerKeys.has(rowKey(reply))) : [];
                    const busy = Boolean(user && generating);
                    active.sawStop = active.sawStop || busy;
                    const settled = Boolean(user && !busy && (active.sawStop || finished(fresh.at(-1))));
                    if (fresh.length && settled) stopObserving(active);
                    const text = fresh.map(reply => reply.childNodes?.length ? markdownChildren(reply).trim() : reply.innerText)
                        .filter(Boolean).join('\n\n').slice(0, 50001);
                    return {valid: true, tracked: true, signedIn: true, topic: active.topic,
                        text, busy, finished: Boolean(fresh.length && settled), settled};
                },

                stop(id) {
                    if (!match(id) || !active.topic || !submittedUser()) return false;
                    const button = stopButton();
                    if (!button) return false;
                    button.click();
                    return true;
                }
            };
        })()";
    }
}
