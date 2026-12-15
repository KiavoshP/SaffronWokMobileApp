import React, { lazy, Suspense, useEffect, useRef, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { directions, eventDate, photoUrl, price, requestCatalog } from './catalog';
import { defaultMenuEvent, homeEvents } from "./eventLocation";
import './styles.css';
import { Rewards } from './CustomerViews';
const Account = lazy(() => import('./Account'));

const tabs = ['Home', 'Menu', 'User', 'Rewards', 'Locator'];
const route = () => tabs.find((tab) => '#' + tab.toLowerCase() === location.hash) || 'Home';

function DishImage({ primary, fallback, eager = false }) {
  const [failed, setFailed] = useState([]);
  const source = [photoUrl(primary), photoUrl(fallback)].find((url) => url && !failed.includes(url));
  return (
    <div className="dish-image">
      {source ? <img alt="" src={source} loading={eager ? 'eager' : 'lazy'} decoding="async"
        onError={() => setFailed((urls) => [...urls, source])} /> : <BrandMark />}
    </div>
  );
}

function BrandMark() {
  return <span className="brand-mark" aria-hidden="true">🔥</span>;
}

function EventCard({ event, children }) {
  return <article className="surface event-card">
    <span className="eyebrow">{eventDate(event)} · {event.truck}</span>
    <h3>{event.name}</h3>
    <p>{event.address}</p>
    {event.hours && <p>{event.hours}</p>}
    {children && <div className="actions">{children}</div>}
  </article>;
}

function Home({ events, specials, openMenu, openLocator }) {
  const [index, setIndex] = useState(0);
  const cards = specials.flatMap((special) => {
    const event = events.find((item) => item.id === special.eventId);
    return event ? [{ special, event }] : [];
  });
  const step = (offset) => setIndex((current) => (current + offset + cards.length) % cards.length);
  const entry = cards[index % cards.length];
  const live = new Set(events.filter((event) => event.isServing).map((event) => event.truckId || event.truck)).size;
  return <>
    <div className="hero">
      <div><p className="eyebrow">Live charcoal kitchen</p><h1>Fire-Grilled Flavor Awaits</h1></div>
      <span className="pill live">{live} {live === 1 ? 'location' : 'locations'} live</span>
    </div>
    <section>
      <div className="section-header">
        <h2 className="eyebrow">🔥 Today’s Fire &amp; Daily Specials</h2>
        {cards.length > 1 && <div className="actions">
          <button aria-label="Previous special" onClick={() => step(-1)}>‹</button>
          <button aria-label="Next special" onClick={() => step(1)}>›</button>
        </div>}
      </div>
      {entry ? <>
        <button className="special-card" onClick={() => openMenu(entry.event, entry.special.dishId)}
          aria-label={entry.special.title + ' · View menu'}>
          <div className="special-photo">
            <DishImage key={entry.special.photoUrl} primary={entry.special.photoUrl} eager />
            <div className="photo-labels"><span className="pill">{entry.special.badge || 'Featured'}</span><span className="pill">{entry.event.name}</span></div>
          </div>
          <div className="special-copy">
            <strong>{entry.special.title}</strong>
            {entry.special.tagline?.trim() && <span>{entry.special.tagline}</span>}
            {entry.special.price != null && <span className="price">Starting at {price(entry.special.price)}</span>}
          </div>
        </button>
        {cards.length > 1 && <div className="carousel-dots" aria-label="Choose a special">
          {cards.map(({ special }, i) => <button key={i} aria-label={special.title} aria-current={i === index % cards.length}
            onClick={() => setIndex(i)} />)}
        </div>}
      </> : <p className="surface empty-special">Something good is cooking!</p>}
    </section>
    <section>
      <div className="section-header">
        <h2 className="eyebrow">📅 Upcoming Events</h2>
        <button className="text-button" onClick={() => openLocator()}>See stops ›</button>
      </div>
      <div className="event-list">
        {events.length ? events.map((event) => <a href="#locator" className="event-link" key={event.id} onClick={() => openLocator(event)}>
          <EventCard event={event} />
        </a>) : <p className="muted">No events are currently listed.</p>}
      </div>
    </section>
  </>;
}

function LocationPicker({ events, selected, select, close }) {
  const dialog = useRef(null);
  useEffect(() => {
    const element = dialog.current;
    element?.showModal();
    return () => element?.close();
  }, []);
  return <dialog ref={dialog} aria-labelledby="location-heading" onCancel={close}>
    <h2 id="location-heading">Choose pickup location</h2>
    <div className="stop-list">
      {events.map((event) => <button key={event.id} className={'stop ' + (event.id === selected?.id ? 'selected' : '')}
        onClick={() => select(event)}>
        <strong>{event.venueName || event.name}</strong>
        <span>{event.truck} · {eventDate(event)}</span>
        <span>{event.address}</span>
      </button>)}
      {!events.length && <p className="muted">No locations are currently listed.</p>}
    </div>
    <button onClick={close}>Cancel</button>
  </dialog>;
}

function Menu({ catalog, event, highlighted, openMenu }) {
  const [picker, setPicker] = useState(false);
  const [category, setCategory] = useState('');
  const [attempt, setAttempt] = useState(0);
  const [result, setResult] = useState(null);
  const focusCard = useRef(null);
  const eventId = event?.id;
  const embedded = catalog.menu?.eventId === eventId ? catalog.menu : null;
  useEffect(() => {
    if (!eventId || (embedded && attempt === 0)) return;
    const controller = new AbortController();
    requestCatalog('/api/events/' + encodeURIComponent(eventId) + '/menu', controller.signal)
      .then((menu) => setResult({ eventId, attempt, menu }))
      .catch(() => {
        if (!controller.signal.aborted) setResult({ eventId, attempt, error: true });
      });
    return () => controller.abort();
  }, [eventId, embedded, attempt]);
  const response = result?.eventId === eventId && result?.attempt === attempt ? result : null;
  const menu = attempt === 0 && embedded ? embedded : response?.menu;
  const dishes = menu?.dishes || [];
  const categories = [...new Set(dishes.map((dish) => dish.category).filter(Boolean))].sort();
  useEffect(() => {
    if (highlighted && menu) {
      focusCard.current?.scrollIntoView({ block: 'center' });
      focusCard.current?.focus({ preventScroll: true });
    }
  }, [highlighted, menu]);
  return <>
    <button className="surface pickup" onClick={() => setPicker(true)}>
      <span><span className="eyebrow">● {event ? 'Menu for ' + event.truck : 'Pickup location'}</span>
        <strong>{event?.venueName || event?.name || 'Choose a location'}</strong></span><span className="pill">⇄ Switch</span>
    </button>
    <div className="section-header">
      <h1>{event?.isServing ? 'Live Menu' : 'Menu'}</h1>
      {event && <span className="pill">{event.isServing ? 'Pay at Pickup' : 'Upcoming'}</span>}
    </div>
    {menu?.venueNote && <p className="surface notice">{menu.venueNote}</p>}
    <p className="notice">Mobile ordering coming soon. Order in person at the truck.</p>
    {categories.length > 0 && <div className="filters" aria-label="Menu categories">
      {['', ...categories].map((item) => <button key={item} aria-pressed={item === category}
        onClick={() => setCategory(item)}>{item || 'All'}</button>)}
    </div>}
    {!event ? <p className="muted">Choose a pickup location to see its menu.</p>
      : response?.error ? <div role="status"><p>The menu could not load.</p><button onClick={() => setAttempt(attempt + 1)}>Retry menu</button></div>
      : !menu ? <p role="status">Loading menu…</p>
      : !dishes.length ? <p>No dishes to display.</p>
      : <div className="menu-grid">
        {dishes.filter((dish) => !category || dish.category === category).map((dish, index) => {
          const focused = Boolean(highlighted && dish.dishId === highlighted);
          return <article key={dish.dishId || index} ref={focused ? focusCard : null} tabIndex={focused ? -1 : undefined}
            className={'surface dish-card' + (focused ? ' highlighted' : '')}>
            <div className="menu-photo">
              <DishImage key={dish.thumbnailUrl || dish.photoUrl} primary={dish.thumbnailUrl} fallback={dish.photoUrl} />
              {dish.soldOut && <span className="pill sold-out">Sold out today</span>}
            </div>
            <div className="dish-copy">
              <h3>{dish.name}</h3>
              {dish.description?.trim() && <p>{dish.description}</p>}
              <div className="dish-prices"><strong className="price">{price(dish.price, menu.currency)}</strong>
                {dish.comboPriceCents != null && <span>Combo {price(dish.comboPriceCents / 100, menu.currency)}</span>}</div>
            </div>
          </article>;
        })}
      </div>}
    {picker && <LocationPicker events={catalog.events} selected={event} close={() => setPicker(false)}
      select={(choice) => { setPicker(false); openMenu(choice); }} />}
  </>;
}

function Locator({ events, focused, openMenu }) {
  const ordered = focused ? [...events.filter((event) => event.id === focused.id), ...events.filter((event) => event.id !== focused.id)] : events;
  return <>
    <p className="eyebrow">Live &amp; upcoming schedule</p><h1>Food Truck Locator</h1>
    <div className="stop-list">
      {ordered.length ? ordered.map((event) => <EventCard key={event.id} event={event}>
        <button onClick={() => openMenu(event)}>View menu</button>
        <a className="button" href={directions(event)} target="_blank" rel="noreferrer">Get directions</a>
      </EventCard>) : <p className="muted">No events are currently listed.</p>}
    </div>
  </>;
}

function App() {
  const [tab, setTab] = useState(route);
  const [session, setSession] = useState(null);
  const [cart, setCart] = useState([]);
  function changeSession(next) {
    if (next?.token !== session?.token) setCart([]);
    setSession(next);
  }
  const [catalog, setCatalog] = useState(null);
  const [error, setError] = useState(false);
  const [retry, setRetry] = useState(0);
  const [selection, setSelection] = useState(null);
  const [located, setLocated] = useState(null);
  const [visitorLocation, setVisitorLocation] = useState(null);
  const shouldLocate = catalog?.events.length > 1 && catalog.events.some(
    (event) => Number.isFinite(event.latitude) && Number.isFinite(event.longitude));
  useEffect(() => {
    if (!shouldLocate || !navigator.geolocation) return;

    let active = true;
    navigator.geolocation.getCurrentPosition(({ coords }) => {
      if (active) setVisitorLocation({ latitude: coords.latitude, longitude: coords.longitude });
    }, () => {}, { timeout: 5000, maximumAge: 300000 });

    return () => { active = false; };
  }, [shouldLocate]);
  useEffect(() => {
    const update = () => setTab(route());
    window.addEventListener('hashchange', update);
    return () => window.removeEventListener('hashchange', update);
  }, []);
  useEffect(() => {
    const controller = new AbortController();
    requestCatalog('/api/bootstrap', controller.signal)
      .then(setCatalog)
      .catch(() => { if (!controller.signal.aborted) setError(true); });
    return () => controller.abort();
  }, [retry]);
  useEffect(() => { window.scrollTo(0, 0); }, [tab]);

  function openMenu(event, dishId) {
    setSelection((previous) => ({ eventId: event.id, dishId, version: (previous?.version || 0) + 1 }));
    location.hash = 'menu';
  }

  function openLocator(event) {
    setLocated(event);
    location.hash = 'locator';
  }

  const events = catalog?.events || [];
  const selected = events.find((event) => event.id === selection?.eventId)
    || defaultMenuEvent(events, catalog?.selectedEventId || catalog?.menu?.eventId, visitorLocation);
  return <div className="app">
    <header className="top"><a href="#home" className="brand"><BrandMark /><span>Saffron<span className="price">Wok</span></span></a></header>
    <nav className="navigation" aria-label="Main navigation">
      {tabs.map((name) => <a href={'#' + name.toLowerCase()} key={name} aria-current={tab === name ? 'page' : undefined}>
        <span className="nav-icon" style={{ maskImage: 'url(/nav_' + name.toLowerCase() + '.svg)' }} />{name}
      </a>)}
    </nav>
    <main className="screen">
      {tab === 'User' ? <Suspense fallback={<p role="status">Loading account…</p>}><Account session={session} setSession={changeSession} cart={cart} setCart={setCart} /></Suspense>
      : tab === 'Rewards' ? <Rewards key={session?.token || "guest"} token={session?.token} />
      : error ? <section className="surface message" role="status"><h1>Events could not load</h1><button onClick={() => { setError(false); setRetry(retry + 1); }}>Retry loading events</button></section>
      : !catalog ? <p role="status">Loading events…</p>
      : tab === 'Home' ? <Home events={homeEvents(events, visitorLocation)} specials={catalog.specials} openMenu={openMenu} openLocator={openLocator} />
      : tab === 'Menu' ? <Menu key={selection?.version || 0} catalog={catalog} event={selected} highlighted={selection?.dishId} openMenu={openMenu} />
      : <Locator events={catalog.events} focused={located} openMenu={openMenu} />}
    </main>
  </div>;
}

createRoot(document.getElementById('root')).render(<App />);
