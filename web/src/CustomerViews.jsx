import React, { useEffect, useRef, useState } from 'react';
import { photoUrl, price } from './catalog';

async function customerRequest(resource, token, options = {}) {
  const { body, signal } = options;
  const response = await fetch('/api/customer/' + resource, {
    headers: { Authorization: 'Bearer ' + token, ...(body && { 'Content-Type': 'application/json' }) },
    method: body ? 'POST' : 'GET', body: body ? JSON.stringify(body) : undefined,
    signal, cache: 'no-store',
  });
  if (!response.ok) throw new Error('Request failed');
  return response.json();
}

function useCustomerData(resource, token, revision = 0) {
  const [result, setResult] = useState(null);
  useEffect(() => {
    if (!token) return;
    const controller = new AbortController();
    customerRequest(resource, token, { signal: controller.signal }).then((data) => {
      if (!controller.signal.aborted) setResult({ token, data });
    }).catch(() => {
      if (!controller.signal.aborted) setResult({ token, unavailable: true });
    });
    return () => controller.abort();
  }, [resource, token, revision]);
  return result?.token === token ? result : null;
}

function OrderPhoto({ line }) {
  const sources = [...new Set([photoUrl(line.thumbnailUrl), photoUrl(line.photoUrl)].filter(Boolean))];
  const [index, setIndex] = useState(0);
  return sources[index] ? <img className="history-photo" src={sources[index]} alt="" loading="lazy"
    onError={() => setIndex((current) => current + 1)} /> : null;
}

function EditHistoryItem({ line, currency, onSave }) {
  return <form className="draft-item" onSubmit={(event) => {
    event.preventDefault();
    const fields = new FormData(event.currentTarget);
    onSave(line, Number(fields.get('quantity')), fields.get('notes'));
  }}>
    <OrderPhoto line={line} />
    <h3>{line.name}</h3>
    {line.description && <p>{line.description}</p>}
    {line.totalCents != null && <p>{price(line.totalCents / 100, currency)} on the original order</p>}
    <label>Quantity <input name="quantity" type="number" min="1" max="99" step="1"
      defaultValue={Math.max(1, Math.min(99, line.quantity))} required /></label>
    <label>Notes <input name="notes" defaultValue={line.notes || ''} maxLength={250} /></label>
    <button type="submit">Add edited copy to draft cart</button>
  </form>;
}

function HistoryDialog({ order, onClose, onAdd }) {
  const dialog = useRef(null);
  const [selected, setSelected] = useState(order.items.length === 1 ? order.items[0] : null);
  useEffect(() => {
    const element = dialog.current;
    element.showModal();
    return () => element.close();
  }, []);

  return <dialog ref={dialog} className="account history-dialog" onCancel={onClose} aria-labelledby="history-heading">
    <h2 id="history-heading">Order {order.orderNumber || order.orderId}</h2>
    {selected ? <>
      <EditHistoryItem key={selected.lineId} line={selected} currency={order.currency} onSave={(...args) => {
        onAdd(...args);
        onClose();
      }} />
      {order.items.length > 1 && <button onClick={() => setSelected(null)}>Back to items</button>}
    </> : <div className="stop-list">
      {order.items.length === 0 && <p>No item details are available.</p>}
      {order.items.map((line) => <div className="history-line" key={line.lineId}>
        <button className="history-item" onClick={() => setSelected(line)}>
          <OrderPhoto line={line} />
          <span><strong>{line.quantity} × {line.name}</strong>
            {line.description && <span className="history-description">{line.description}</span>}</span>
        </button>
        <button className="history-add" aria-label={'Add ' + line.name + ' to draft cart'}
          onClick={() => { onAdd(line); onClose(); }}>+</button>
      </div>)}
    </div>}
    <button onClick={onClose}>Close</button>
  </dialog>;
}

export function OrderHistory({ token, cart, setCart }) {
  const history = useCustomerData('orders', token);
  const [cartOpen, setCartOpen] = useState(false);
  const [selectedOrder, setSelectedOrder] = useState(null);
  const orders = Array.isArray(history?.data?.orders) ? history.data.orders.slice(0, 3) : [];

  function add(line, quantity = line.quantity, notes = line.notes || '') {
    setCart((items) => [...items, { id: crypto.randomUUID(), name: line.name, quantity, notes }]);
    setCartOpen(true);
  }

  return <section className="history">
    <h2>Order history</h2>
    {history === null ? <p role="status">Loading orders…</p>
      : !Array.isArray(history.data?.orders) ? <p role="status">Order history is temporarily unavailable.</p>
      : orders.length === 0 ? <a className="button" href="#menu">Order now</a>
      : orders.map((order) => <button className="surface history-order history-item" key={order.orderId}
        onClick={() => setSelectedOrder(order)}>
        {order.items[0] && <OrderPhoto line={order.items[0]} />}
        <span><strong>Order {order.orderNumber || order.orderId}</strong>
          <span className="history-description">{order.status} · {new Date(order.placedAt).toLocaleDateString()}</span></span>
      </button>)}
    {selectedOrder && <HistoryDialog order={selectedOrder} onAdd={add} onClose={() => setSelectedOrder(null)} />}
    {cart.length > 0 && <details className="surface history-order" open={cartOpen}
      onToggle={(event) => setCartOpen(event.currentTarget.open)}>
      <summary>Draft cart</summary>
      <p>Ordering and checkout are coming soon.</p>
      {cart.map((item) => <div className="draft-item" key={item.id}>
        <strong>{item.name}</strong>
        <label>Quantity <input type="number" min="1" max="99" value={item.quantity}
          onChange={({ target }) => {
            const quantity = Math.min(99, Math.max(1, Math.trunc(Number(target.value))));
            setCart((items) => items.map((entry) => entry.id === item.id ? { ...entry, quantity } : entry));
          }} /></label>
        <label>Notes <input value={item.notes} maxLength={250}
          onChange={({ target }) => setCart((items) => items.map((entry) =>
            entry.id === item.id ? { ...entry, notes: target.value } : entry))} /></label>
        <button onClick={() => setCart((items) => items.filter((entry) => entry.id !== item.id))}>Remove</button>
      </div>)}
    </details>}
  </section>;
}

export function Rewards({ token }) {
  const [revision, setRevision] = useState(0);
  const rewards = useCustomerData('rewards', token, revision);
  const [qr, setQr] = useState(null);
  const [state, setState] = useState('ready');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState(false);

  useEffect(() => {
    if (!qr || !token) return;
    const controller = new AbortController();
    let timer;
    async function poll() {
      try {
        const receipt = await customerRequest('rewards/qr/' + qr.redemptionRef, token, { signal: controller.signal });
        if (controller.signal.aborted) return;
        setState(receipt.state);
        if (receipt.state === 'redeemed') {
          setRevision((value) => value + 1);
          return;
        }
      } catch {
        if (controller.signal.aborted) return;
        if (Date.now() >= Date.parse(qr.expiresAt)) setState('expired');
      }
      timer = setTimeout(poll, 3000);
    }
    timer = setTimeout(poll, 2000);
    return () => { controller.abort(); clearTimeout(timer); };
  }, [qr, token]);

  async function issue(tierId) {
    setBusy(true);
    setError(false);
    try {
      const code = await customerRequest('rewards/qr', token, { body: { tierId } });
      setState('ready');
      setQr(code);
    } catch {
      setError(true);
    } finally {
      setBusy(false);
    }
  }

  return <><h1>SaffronWok Rewards</h1><section className="surface rewards message">
    <h2 className="eyebrow">🔥 Ember Club</h2>
    <p>Provide your phone number at the register to collect points.</p>
    {!token ? <p><a className="button" href="#user">Sign in to see your rewards</a></p>
      : rewards === null ? <p role="status">Loading rewards…</p>
      : !Array.isArray(rewards.data?.rewards) ? <p role="status">Rewards are temporarily unavailable.</p>
      : <><p><strong>{rewards.data.points} points</strong></p>
        <h3>Available rewards</h3>
        {rewards.data.rewards.length === 0 ? <p>No rewards are available yet.</p>
          : <ul>{rewards.data.rewards.map((reward) => <li key={reward.tierId}>
            <strong>{reward.name}</strong> · {reward.pointsRequired} pts
            {reward.description && <div>{reward.description}</div>}
            {rewards.data.qrEnabled && reward.eligible &&
              <button disabled={busy || Boolean(qr)} onClick={() => issue(reward.tierId)}>Redeem</button>}
          </li>)}</ul>}</>}
    {error && <p role="alert">The reward code could not be created. Refresh your rewards and try again.</p>}
    {qr && <section className="surface reward-qr" aria-label="Reward QR code">
      <p role="status">{state === 'redeemed' ? 'Reward redeemed.'
        : state === 'expired' ? 'This code has expired.'
        : state === 'scanned' ? 'Scanned. Waiting for checkout.'
        : 'Show this code to the cashier.'}</p>
      {(state === 'ready' || state === 'scanned') &&
        <img alt="Reward QR code to scan at checkout" src={'data:image/png;base64,' + qr.pngBase64} />}
      <button onClick={() => setQr(null)}>Close</button>
    </section>}
  </section></>;
}
