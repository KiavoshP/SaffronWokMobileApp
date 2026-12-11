const apiOrigin = (import.meta.env.VITE_API_ORIGIN || '').replace(/\/$/, '');

export async function requestCatalog(path, signal) {
  const response = await fetch(apiOrigin + path, { signal });
  if (!response.ok) throw new Error('Catalog request failed.');
  return response.json();
}

export function eventDate(event) {
  if (event.isServing) return 'Serving now';
  if (!event.startsAt) return 'Upcoming';
  const options = { weekday: 'short', month: 'short', day: 'numeric' };
  const date = new Date(event.startsAt);
  if (Number.isNaN(date.valueOf())) return 'Upcoming';
  try {
    return new Intl.DateTimeFormat(undefined, { ...options, timeZone: event.timeZone || undefined }).format(date);
  } catch {
    return new Intl.DateTimeFormat(undefined, options).format(date);
  }
}

export function price(value, currency = 'USD') {
  return new Intl.NumberFormat(undefined, { style: 'currency', currency }).format(value);
}

export function directions(event) {
  const destination = event.address || [event.latitude, event.longitude].join(',');
  return 'https://www.google.com/maps/dir/?api=1&destination=' + encodeURIComponent(destination);
}

export function photoUrl(value) {
  try {
    return new URL(value).protocol === 'https:' ? value : null;
  } catch {
    return null;
  }
}
