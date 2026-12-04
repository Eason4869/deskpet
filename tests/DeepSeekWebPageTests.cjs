const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const site = 'https://chat.deepseek.com';
const first = '/a/chat/s/1f88eba0-3be7-4cda-8c70-2b97befd7987';
const second = '/a/chat/s/fd7c3ddc-dfd7-45cb-b2cc-b1e9cbc98e10';

function fixture(startPath = '/') {
    const source = path.join(__dirname, '../src/DeepSeekWebPage.cs');
    const script = fs.readFileSync(source, 'utf8').match(/const string Script = @"([\s\S]*?)";/)[1].replace(/""/g, '"');
    const observers = new Set();
    const state = { location: { origin: site, pathname: startPath, search: '', hash: '' },
        answers: [], users: [], textNodes: [], buttons: [], links: [], sent: [], stops: 0, namedComposer: true, extraEditors: [],
        flush() { for (const observer of observers) observer(); },
    };
    let position = 0;
    const node = (text, attributes = {}, reason = false) => ({
        position: position++,
        innerText: text, getClientRects: () => [1], getAttribute: key => attributes[key] ?? null,
        matches: () => false,
        querySelector: () => null,
        closest: selector => {
            if (reason && selector.includes('ds-think-content')) return {};
            if (attributes.sidebar && selector.includes('[role=navigation]')) return {};
            if (selector === '[data-virtual-list-item-key]' && attributes.virtualKey)
                return { getAttribute: () => attributes.virtualKey, querySelectorAll: () => attributes.actions || [] };
            return null;
        },
        compareDocumentPosition(other) { return this.position < other.position ? 4 : 2; },
    });
    const toolbar = { querySelectorAll: () => state.buttons };
    const composer = {
        ...node(''), parentElement: { parentElement: { parentElement: toolbar } }, value: '', focus() {}, dispatchEvent(event) {
            if (event.type === 'keydown') {
                state.sent.push(this.value);
                state.users.push(node(this.value));
                this.value = '';
            }
        },
    };
    const document = {
        body: {},
        querySelector() { return null; },
        createTreeWalker() {
            let index = 0;
            return { nextNode: () => index < state.textNodes.length ? { parentElement: state.textNodes[index++] } : null };
        },
        querySelectorAll(selector) {
            if (selector === 'textarea#chat-input') return state.namedComposer ? [composer] : [];
            if (selector === 'textarea') return [composer, ...state.extraEditors];
            if (selector.includes('button')) return state.buttons;
            if (selector.includes('data-message-author-role')) return state.users;
            if (selector === '.ds-markdown') return state.answers;
            if (selector === 'a[href]') return state.links;
            return [];
        },
    };
    class MutationObserver {
        constructor(callback) { this.callback = callback; }
        observe() { observers.add(this.callback); }
        disconnect() { observers.delete(this.callback); }
    }
    const textarea = { prototype: Object.defineProperty({}, 'value', { set(value) { this.value = value; } }) };
    const Event = class { constructor(type) { this.type = type; } };
    const page = vm.runInNewContext(script, { document, location: state.location, URL, MutationObserver,
        NodeFilter: { SHOW_TEXT: 4 }, setTimeout: () => 1, clearTimeout() {},
        HTMLTextAreaElement: textarea, InputEvent: Event, KeyboardEvent: Event });
    return { page, node, composer, state, stop: { ...node('', { 'aria-label': 'Stop generating' }), click() { state.stops++; } } };
}

function element(tag, children, attributes = {}) {
    const childNodes = children.map(child => typeof child === 'string' ? { nodeType: 3, nodeValue: child } : child);
    const textContent = childNodes.map(child => child.nodeValue ?? child.textContent).join('');
    return { nodeType: 1, localName: tag, childNodes, children: childNodes.filter(child => child.nodeType === 1), textContent,
        getAttribute: key => attributes[key] ?? null };
}

test('sign-in probe requires the exact official chat origin and composer', () => {
    const { page, state } = fixture();
    assert.equal(page.probe().signedIn, true);
    state.location.pathname = '/sign_in';
    assert.equal(page.probe().signedIn, false);
    state.location.pathname = '/';
    state.location.origin = `${site}.example.net`;
    assert.equal(page.probe().signedIn, false);
});

test('accepts the live unnamed editor only when it is unambiguous and no login control is shown', () => {
    const { page, state, node } = fixture();
    state.namedComposer = false;
    assert.equal(page.probe().signedIn, true);
    state.buttons.push(node('登录'));
    assert.equal(page.probe().signedIn, false);
    state.buttons.length = 0;
    state.extraEditors.push(node(''));
    assert.equal(page.probe().signedIn, false);
});

test('rejects sending on a different bound topic without touching its composer', () => {
    const { page, state, composer } = fixture(second);
    assert.equal(page.start('first-send', first, 'Hello'), 'wrong-topic');
    assert.deepEqual(state.sent, []);
    assert.equal(composer.value, '');
});

test('does not treat an unloaded or deleted bound topic as an empty conversation', () => {
    const { page, state } = fixture(first);
    assert.equal(page.probe().hasHistory, false);
    assert.equal(page.start('bound-send', first, 'Hello'), 'wrong-topic');
    assert.deepEqual(state.sent, []);
});

test('streams fresh visible answer nodes, excluding reasoning and previous replies', () => {
    const { page, node, state, stop } = fixture(first);
    state.answers.push(node('previous reply'));
    assert.equal(page.start('active-send', first, '你好'), 'sent');
    assert.deepEqual(state.sent, ['你好']);
    assert.equal(page.read('active-send').text, '');
    state.buttons.push(stop);
    state.answers.push(node('private reasoning', {}, true), node('第一段'));
    assert.equal(page.read('active-send').busy, true);
    assert.equal(page.read('active-send').text, '第一段');
    state.answers.at(-1).innerText += '\n第二段';
    assert.equal(page.read('active-send').text, '第一段\n第二段');
    state.location.pathname = second;
    assert.equal(page.read('active-send').valid, false);
    assert.equal(page.stop('active-send'), false);
    assert.equal(state.stops, 0);
});

test('continues the reopened topic when its virtual list drops older rendered replies', () => {
    const { page, node, state, stop } = fixture(first);
    state.answers.push(node('Older reply'));
    state.users.push(node('哈哈哈'));
    const previous = node('Previous reply');
    state.answers.push(previous);
    assert.equal(page.start('resumed-send', first, '哈哈哈'), 'sent');
    state.answers.shift();
    state.buttons.push(stop);
    state.answers.push(node('New reply'));
    assert.equal(page.read('resumed-send').busy, true);
    assert.equal(page.read('resumed-send').text, 'New reply');
    assert.deepEqual(state.sent, ['哈哈哈']);
});

test('finds an exact new prompt in the transcript when only an older row has a role marker', () => {
    const { page, node, state, stop } = fixture(first);
    state.users.push(node('哈哈哈'));
    state.answers.push(node('Previous reply'));
    assert.equal(page.start('resumed-send', first, '哈哈哈'), 'sent');
    state.textNodes.push(state.users.pop());
    state.buttons.push(stop);
    state.answers.push(node('New reply'));
    assert.equal(page.read('resumed-send').text, 'New reply');
});

test('recognizes a fast reply in an existing topic even if stop disappears between host polls', () => {
    const { page, node, state, stop } = fixture(first);
    state.answers.push(node('Previous reply'));
    assert.equal(page.start('resumed-send', first, 'Hello'), 'sent');
    state.buttons.push(stop);
    state.flush();
    state.answers.push(node('Fast reply'));
    state.buttons.length = 0;
    state.flush();
    assert.equal(page.read('resumed-send').finished, true);
});

test('only accepts the witnessed current reply when the previous rows remount or disappear', () => {
    const { page, node, state, stop } = fixture(first);
    state.users.push(node('Hello', { virtualKey: '9' }));
    state.answers.push(node('Previous reply', { virtualKey: '10' }));
    assert.equal(page.start('resumed-send', first, 'Hello'), 'sent');
    const newUser = state.users.pop();
    state.users.splice(0, 1, node('Hello', { virtualKey: '9' }));
    state.answers.splice(0, 1, node('Previous reply', { virtualKey: '10' }));
    assert.equal(page.read('resumed-send').text, '');
    state.buttons.push(stop);
    state.users.splice(0, 1, node('Hello', { virtualKey: '3' }));
    state.answers.splice(0, 1, node('Previously offscreen reply', { virtualKey: '4' }));
    state.flush();
    assert.equal(page.read('resumed-send').text, '');
    state.users.splice(0, 1, { ...newUser, closest: node('', { virtualKey: '11' }).closest });
    state.answers.length = 0;
    state.flush();
    state.answers.push(node('Actual reply', { virtualKey: '12' }));
    state.buttons.length = 0;
    assert.equal(page.read('resumed-send').text, 'Actual reply');
    assert.equal(page.read('resumed-send').finished, true);
});

test('accepts completion from the current reply row quota control without relying on polling stop', () => {
    const { page, node, state } = fixture(first);
    state.answers.push(node('Previous reply'));
    assert.equal(page.start('resumed-send', first, 'Hello'), 'sent');
    state.answers.push(node('Fast reply', { virtualKey: 'new-answer', actions: [node('', { 'aria-label': '本轮消耗额度' })] }));
    assert.equal(page.read('resumed-send').finished, true);
});

test('reads only the requested official topic title and waits for its generated label', () => {
    const { page, node, state } = fixture(second);
    const expected = node('新对话', { href: first, sidebar: true });
    expected.getClientRects = () => [];
    state.links.push(node('Other topic', { href: second, sidebar: true }),
        node('Foreign placeholder', { href: `${site}.example.net${first}`, sidebar: true }),
        node('Link in a transcript', { href: first }), expected);
    assert.equal(page.title(first), '');
    expected.innerText = '树木和花卉';
    assert.equal(page.title(first), '树木和花卉');
    assert.equal(page.title(second), 'Other topic');
    state.location.pathname = '/sign_in';
    assert.equal(page.title(first), '');
});

test('fresh send binds one newly observed official topic before snapshots and stop', () => {
    const { page, node, composer, state, stop } = fixture();
    assert.equal(page.start('fresh-send', '', '新问题'), 'sent');
    state.answers.push(node('第一段'));
    assert.equal(page.read('fresh-send').text, '');
    state.location.pathname = first;
    state.buttons.push(stop);
    assert.equal(page.read('fresh-send').topic, first);
    assert.equal(page.read('fresh-send').text, '第一段');
    assert.equal(page.stop('foreign-send'), false);
    assert.equal(page.stop('fresh-send'), true);
    assert.equal(state.stops, 1);
    state.location.pathname = second;
    assert.equal(page.read('fresh-send').valid, false);
    composer.value = '未发送的草稿';
    assert.equal(page.start('new-send', second, 'Never overwrite'), 'busy');
    state.buttons.length = 0;
    assert.equal(page.start('new-send', second, 'Never overwrite'), 'draft');
    assert.equal(composer.value, '未发送的草稿');
    assert.deepEqual(state.sent, ['新问题']);
});

test('does not stream or stop an unrelated topic reached after a fresh submission', () => {
    const { page, node, state, stop } = fixture();
    assert.equal(page.start('fresh-send', '', '本次发送的问题'), 'sent');
    state.location.pathname = second;
    state.users.splice(0, state.users.length, node('另一条会话的问题'));
    state.answers.push(node('另一条会话的答案'));
    state.buttons.push(stop);
    assert.equal(page.read('fresh-send').topic, '');
    assert.equal(page.read('fresh-send').text, '');
    assert.equal(page.stop('fresh-send'), false);
    assert.equal(state.stops, 0);
});

test('does not mistake an old single-turn topic with the same prompt for the fresh submission', () => {
    const { page, node, state } = fixture();
    assert.equal(page.start('fresh-send', '', 'Hello'), 'sent');
    state.location.pathname = second;
    state.users.splice(0, state.users.length, node('Hello'));
    state.answers.push(node('Self-contained old answer'));
    assert.equal(page.read('fresh-send').topic, '');
    assert.equal(page.read('fresh-send').text, '');
});

test('never claims a previously linked topic even when it has an active stop control', () => {
    const { page, node, state, stop } = fixture();
    state.links.push(node('Old topic', { href: `${site}${second}?source=sidebar` }));
    assert.equal(page.start('fresh-send', '', 'Hello'), 'sent');
    state.location.pathname = second;
    state.users.splice(0, state.users.length, node('Hello'));
    state.buttons.push(stop);
    state.answers.push(node('Previously known topic'));
    assert.equal(page.read('fresh-send').topic, '');
    assert.equal(page.stop('fresh-send'), false);
    assert.equal(state.stops, 0);
});

test('observes a new topic’s fast generation between host polls', () => {
    const { page, node, state, stop } = fixture();
    assert.equal(page.start('fresh-send', '', 'Hello'), 'sent');
    state.location.pathname = first;
    state.buttons.push(stop);
    state.flush();
    state.answers.push(node('Fast current answer'));
    state.buttons.length = 0;
    state.flush();
    const final = page.read('fresh-send');
    assert.equal(final.topic, first);
    assert.equal(final.text, 'Fast current answer');
    assert.equal(final.finished, true);
});

test('recognizes the live composer’s unlabeled stop icon and ignores unrelated icons', () => {
    const { page, node, state } = fixture();
    const outline = 'M2 4.88C2 3.68009 2 3.08013 2.30557 2.62162';
    const icon = {
        ...node(''),
        matches: selector => selector === '.ds-button--circle',
        querySelector: selector => selector.startsWith('svg path[d^="') && outline.startsWith(selector.split('"')[1]) ? {} : null,
        click() { state.stops++; },
    };
    assert.equal(page.start('fresh-send', '', 'Hello'), 'sent');
    state.location.pathname = first;
    state.buttons.push({ ...icon, matches: () => false });
    assert.equal(page.read('fresh-send').busy, false);
    state.buttons.splice(0, 1, icon);
    state.flush();
    state.answers.push(node('First part'));
    assert.equal(page.read('fresh-send').topic, first);
    assert.equal(page.read('fresh-send').text, 'First part');
    assert.equal(page.stop('fresh-send'), true);
    state.buttons.length = 0;
    assert.equal(page.read('fresh-send').finished, true);
});

test('an empty submitted row can establish identity before its answer appears', () => {
    const { page, node, state } = fixture();
    assert.equal(page.start('fresh-send', '', 'Hello'), 'sent');
    state.location.pathname = first;
    state.flush();
    state.answers.push(node('Current response'));
    assert.equal(page.read('fresh-send').topic, first);
    assert.equal(page.read('fresh-send').text, 'Current response');
    state.users.splice(0, state.users.length, node('Hello'));
    state.answers.splice(0, state.answers.length, node('Old response loaded after the transition'));
    assert.equal(page.read('fresh-send').valid, false);
});

test('the same fresh topic retains its submitted virtual row when the site remounts it', () => {
    const { page, node, composer, state, stop } = fixture();
    const dispatch = composer.dispatchEvent;
    composer.dispatchEvent = function (event) {
        dispatch.call(this, event);
        if (event.type === 'keydown') state.users.splice(-1, 1, node(state.sent.at(-1), { virtualKey: '11' }));
    };
    assert.equal(page.start('fresh-send', '', 'Hello'), 'sent');
    state.location.pathname = first;
    state.buttons.push(stop);
    state.flush();
    assert.equal(page.read('fresh-send').topic, first);

    state.users.splice(-1, 1, node('Hello', { virtualKey: '11' }));
    state.answers.push(node('Current reply', { virtualKey: '12' }));
    state.flush();
    assert.equal(page.read('fresh-send').text, 'Current reply');
    assert.equal(page.stop('fresh-send'), true);

    state.location.pathname = second;
    assert.equal(page.read('fresh-send').valid, false);
    assert.equal(page.stop('fresh-send'), false);
});

test('distinguishes a rejected tracked turn from its absence after the website document changes', () => {
    const { page, node, state } = fixture();
    assert.equal(page.start('fresh-send', '', 'Hello'), 'sent');
    state.location.pathname = first;
    state.flush();
    state.users.splice(-1, 1, node('Hello'));
    assert.equal(page.read('fresh-send').valid, false);
    assert.equal(page.read('fresh-send').tracked, true);

    const reloaded = fixture(first);
    assert.equal(reloaded.page.read('fresh-send').tracked, false);
});

test('preserves answer links, code, lists and table cells across response fragments', () => {
    const { page, node, state, stop } = fixture(first);
    state.answers.push(node('Previous reply'));
    assert.equal(page.start('bound-send', first, 'What is the syntax?'), 'sent');
    const content = children => ({ ...node('Rendered answer'), ...element('div', children) });
    state.answers.push(content([
        element('p', ['Read ', element('a', ['the docs'], { href: 'https://example.com/docs(a)' }), '. ',
            element('a', ['Local file'], { href: 'file:///C:/example.txt' })]),
        element('pre', [element('code', ['console.log(`hello`);\n'], { class: 'language-js' })]),
        element('ol', [element('li', ['First']), element('li', ['Second'])]),
    ]), content([
        element('table', [element('thead', [element('tr', [element('th', ['Name']), element('th', ['Value'])])]),
            element('tbody', [element('tr', [element('td', ['A | B']), element('td', [element('code', ['ok'])])])])]),
    ]));
    state.buttons.push(stop);
    assert.equal(page.read('bound-send').text, [
        'Read [the docs](<https://example.com/docs(a)>). Local file', '',
        '```js', 'console.log(`hello`);', '```', '',
        '1. First', '2. Second', '',
        '| Name | Value |', '| --- | --- |', '| A \\| B | `ok` |',
    ].join('\n'));
});
