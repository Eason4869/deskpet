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
    const state = { location: { origin: site, pathname: startPath, search: '', hash: '' }, answers: [], users: [], buttons: [], sent: [], stops: 0 };
    let position = 0;
    const node = (text, attributes = {}, reason = false) => ({
        position: position++,
        innerText: text, getClientRects: () => [1], getAttribute: key => attributes[key] ?? null,
        closest: selector => reason && selector.includes('ds-think-content') ? {} : null,
        compareDocumentPosition(other) { return this.position < other.position ? 4 : 2; },
    });
    const composer = {
        ...node(''), value: '', focus() {}, dispatchEvent(event) {
            if (event.type === 'keydown') {
                state.sent.push(this.value);
                state.users.push(node(this.value));
                this.value = '';
            }
        },
    };
    const document = {
        querySelectorAll(selector) {
            if (selector.includes('textarea')) return [composer];
            if (selector.includes('button')) return state.buttons;
            if (selector.includes('data-message-author-role')) return state.users;
            if (selector === '.ds-markdown') return state.answers;
            return [];
        },
    };
    const textarea = { prototype: Object.defineProperty({}, 'value', { set(value) { this.value = value; } }) };
    const Event = class { constructor(type) { this.type = type; } };
    const page = vm.runInNewContext(script, { document, location: state.location, HTMLTextAreaElement: textarea, InputEvent: Event, KeyboardEvent: Event });
    return { page, node, composer, state, stop: { ...node('', { 'aria-label': 'Stop generating' }), click() { state.stops++; } } };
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
