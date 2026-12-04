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
            function linkedTopics() {
                const paths = new Set();
                for (const link of document.querySelectorAll('a[href]')) {
                    let address;
                    try { address = new URL(link.getAttribute('href'), origin); } catch { continue; }
                    if (address.origin === origin && !address.username && !address.password && topicPattern.test(address.pathname))
                        paths.add(address.pathname);
                }
                return paths;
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
                visible(element) && !element.closest('.ds-think-content, [data-testid*=reasoning], textarea'));
            const userSelectors = '[data-message-author-role=user], [data-role=user], [data-testid^=user-message], .ds-user-message, .fbb737a4';
            const userMessages = () => Array.from(document.querySelectorAll(userSelectors)).filter(element =>
                visible(element) && textOf(element) && !(element.parentElement && element.parentElement.closest(userSelectors)));
            const textOf = element => (element.innerText || '').replace(/\r\n/g, '\n').replace(/\u00a0/g, ' ').trim();
            const follows = (earlier, later) => Boolean(earlier.compareDocumentPosition(later) & 4);
            // The site's CSS can change. Use visible exact text, outside controls and assistant text, if role markers are absent.
            function exactText(text) {
                if (!document.body) return [];
                const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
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
                return Boolean(message && control(/^(regenerate|retry|regenerate-response|重新生成|重新回答|重试)$/i, message));
            };
            let active = null;
            const invalid = () => ({valid: false, signedIn: signedIn(), signedOut: signedOut(), topic: '', text: '', busy: false, finished: false});

            function stopObserving(state) {
                if (state.observer) {
                    state.observer.disconnect();
                    clearTimeout(state.observerTimeout);
                    state.observer = null;
                }
            }

            function submittedUser() {
                const users = userMessages();
                if (!active.expectedTopic && users.length > 1) return null;
                const user = (users.length ? users : exactText(active.prompt)).at(-1);
                if (!user || textOf(user) !== active.prompt || active.oldUsers.has(user)) return null;
                const earlier = active.count > 0 ? answers()[active.count-1] : null;
                if (active.count > 0 && (!earlier || !follows(earlier,user))) return null;
                return user;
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
                if (state.freshUser && user !== state.freshUser) {
                    state.rejected = true;
                    stopObserving(state);
                    return;
                }
                const emptyTurn = !answers().some(answer => follows(user,answer) && textOf(answer));
                if (!current) {
                    if (freshPaths.includes(path()) && emptyTurn) state.freshUser = user;
                    return;
                }
                const generating = Boolean(stopButton());
                // Matching text alone can also occur in an old topic. Require the same live empty turn
                // as on the new-chat page, or observe generation for the newly rendered user row.
                if (generating || (state.freshUser === user && emptyTurn)) {
                    state.topic = current;
                    state.freshUser = user;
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
                    const oldUsers = new Set([...userMessages(), ...exactText(prompt)]);
                    if (active) stopObserving(active);
                    active = {id, topic: expectedTopic, expectedTopic, prompt, oldUsers, baseline: new Set(baseline), count: baseline.length};
                    const state = active;
                    if (!expectedTopic) {
                        state.previousTopics = linkedTopics();
                        state.observer = new MutationObserver(() => inspectFresh(state));
                        state.observer.observe(document.body, {subtree: true, childList: true, characterData: true, attributes: true,
                            attributeFilter: ['aria-label', 'title', 'data-testid', 'disabled', 'aria-disabled', 'class', 'd']});
                        state.observerTimeout = setTimeout(() => stopObserving(state), 180000);
                    }
                    box.focus();
                    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(box, text);
                    box.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: text }));
                    const send = control(/^(send|send message|send-message|发送|发送消息)$/i);
                    if (send) send.click();
                    else box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', keyCode: 13, which: 13, bubbles: true, cancelable: true }));
                    if (!expectedTopic) inspectFresh(state);
                    return 'sent';
                },

                read(id) {
                    if (!match(id)) return invalid();
                    const current = answers();
                    const user = active.topic && !composer().value.trim() ? submittedUser() : null;
                    const reply = user && current.length > active.count ? current.at(-1) : null;
                    const fresh = reply && !active.baseline.has(reply) && follows(user,reply) ? reply : null;
                    const busy = Boolean(user && stopButton());
                    active.sawStop = active.sawStop || busy;
                    const settled = Boolean(user && !busy && (active.sawStop || finished(fresh)));
                    if (fresh && settled) stopObserving(active);
                    return {valid: true, signedIn: true, topic: active.topic,
                        text: fresh ? fresh.innerText.slice(0, 50001) : '', busy, finished: Boolean(fresh && settled), settled};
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
