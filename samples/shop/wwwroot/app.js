// The page: pick a shop, quote or place orders, and see its orders, notifications, rule problems
// and rules files. Plain JavaScript over the JSON endpoints, with no build step.

const state = { shop: null, details: null, file: null };

const $ = selector => document.querySelector(selector);

function element(tag, text, className) {
  const e = document.createElement(tag);
  if (text !== undefined) e.textContent = text;
  if (className) e.className = className;
  return e;
}

function money(amount) {
  return `${Number(amount).toFixed(2)} ${state.details?.currency ?? ''}`;
}

async function getJson(url) {
  const response = await fetch(url);
  if (!response.ok) throw new Error(`${url}: ${response.status}`);
  return response.json();
}

async function postJson(url, body) {
  const response = await fetch(url, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify(body),
  });
  return { ok: response.ok, status: response.status, body: await response.json() };
}

// Shops

async function loadShops() {
  const shops = await getJson('/shops');
  const select = $('#shop');
  for (const shop of shops) {
    const option = element('option', shop.name);
    option.value = shop.id;
    select.append(option);
  }
  select.addEventListener('change', () => selectShop(select.value));
  await selectShop(shops[0].id);
}

async function selectShop(id) {
  state.shop = id;
  await refresh();
  renderForm();
  renderRulesFiles();
}

async function refresh() {
  state.details = await getJson(`/shops/${state.shop}`);
  renderOrders();
  renderNotifications();
  renderProblems();
}

// The order form

function renderForm() {
  const { customers, products } = state.details;
  const customer = $('#order select[name=customer]');
  customer.replaceChildren(...customers.map(c => {
    const option = element('option', `${c.name} (${c.tier})`);
    option.value = c.id;
    return option;
  }));

  $('#products tbody').replaceChildren(...products.map(p => {
    const row = element('tr');
    row.append(element('td', p.name), element('td', money(p.price), 'number'));
    const cell = element('td');
    const quantity = element('input');
    quantity.type = 'number';
    quantity.min = '0';
    quantity.value = '0';
    quantity.dataset.sku = p.sku;
    cell.append(quantity);
    row.append(cell);
    return row;
  }));
  $('#result').replaceChildren();
}

function orderFromForm() {
  const form = $('#order');
  return {
    customer: form.customer.value,
    code: form.code.value,
    lines: [...form.querySelectorAll('input[data-sku]')]
      .filter(input => Number(input.value) > 0)
      .map(input => ({ sku: input.dataset.sku, quantity: Number(input.value) })),
  };
}

async function submitOrder(event) {
  event.preventDefault();
  const place = event.submitter?.value === 'place';
  const url = `/shops/${state.shop}/${place ? 'orders' : 'quote'}`;
  const { ok, body } = await postJson(url, orderFromForm());
  showResult(ok, place ? body.order : body, body);
  if (place && ok) await refresh();
}

function showResult(ok, order, body) {
  const result = $('#result');
  if (!ok) {
    result.replaceChildren(element('p', Object.values(body.errors ?? {}).flat().join(' ') || 'Something went wrong.', 'error'));
    return;
  }

  const lines = [
    element('p', `Total ${money(order.total)}, ${order.percent}% off (${money(order.discount)}), pays ${money(order.pays)}`),
  ];
  if (order.reasons.length) lines.push(element('p', `Why: ${order.reasons.join('; ')}`));
  if (order.decision) lines.push(element('p', `${order.id}: ${order.decision}${order.decisionReason ? ` (${order.decisionReason})` : ''}`));
  for (const problem of body.problems) lines.push(element('p', describeProblem(problem), 'error'));
  result.replaceChildren(...lines);
}

// Orders, notifications and problems

function renderOrders() {
  $('#orders tbody').replaceChildren(...state.details.orders.map(o => {
    const row = element('tr');
    row.append(
      element('td', o.id),
      element('td', o.customer),
      element('td', money(o.total), 'number'),
      element('td', `${o.percent}%`, 'number'),
      element('td', money(o.pays), 'number'),
      element('td', o.decision ?? ''),
      element('td', o.tags.join(', ')));
    row.title = [...o.reasons, o.decisionReason].filter(Boolean).join('; ');
    return row;
  }));
}

function renderNotifications() {
  const list = state.details.notifications;
  $('#notifications').replaceChildren(...(list.length
    ? list.map(n => element('li', `To ${n.to}: ${n.message}`))
    : [element('li', 'None yet.', 'quiet')]));
}

function describeProblem(p) {
  return `${p.file}${p.line ? `:${p.line}:${p.column}` : ''}: ${p.message}`;
}

function renderProblems() {
  const list = state.details.problems;
  $('#problems').replaceChildren(...(list.length
    ? list.map(p => element('li', describeProblem(p), 'error'))
    : [element('li', 'None: every rule ran.', 'quiet')]));
}

// Rules files

function renderRulesFiles() {
  $('#rules-files').replaceChildren(...state.details.rules.map(file => {
    const button = element('button', file);
    button.type = 'button';
    button.addEventListener('click', () => showRules(file));
    return button;
  }));
  showRules(state.details.rules.includes('pricing.smolt') ? 'pricing.smolt' : state.details.rules[0]);
}

async function showRules(file) {
  state.file = file;
  for (const button of $('#rules-files').children) button.classList.toggle('selected', button.textContent === file);
  const response = await fetch(`/shops/${state.shop}/rules/${file}`);
  $('#rules-text').textContent = response.ok ? await response.text() : '';
}

$('#order').addEventListener('submit', submitOrder);
loadShops();
