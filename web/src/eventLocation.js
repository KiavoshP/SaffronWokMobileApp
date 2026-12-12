export function eventDistance(event, location) {
  if (!location || !Number.isFinite(event.latitude) || !Number.isFinite(event.longitude))
    return Infinity;

  const radians = Math.PI / 180;
  const latitudeDelta = (event.latitude - location.latitude) * radians;
  const longitudeDelta = (event.longitude - location.longitude) * radians;
  // This is the square of half the chord distance, enough to rank stops.
  return Math.sin(latitudeDelta / 2) ** 2
    + Math.cos(location.latitude * radians) * Math.cos(event.latitude * radians)
    * Math.sin(longitudeDelta / 2) ** 2;
}

export function startTime(event) {
  const timestamp = Date.parse(event.startsAt);
  return Number.isFinite(timestamp) ? timestamp : Infinity;
}

export function homeEvents(events, location) {
  return events.toSorted((left, right) =>
    Number(right.isServing) - Number(left.isServing)
    || startTime(left) - startTime(right)
    || eventDistance(left, location) - eventDistance(right, location));
}

export function defaultMenuEvent(events, preferredId, location) {
  const serving = events.filter((event) => event.isServing);
  const candidates = serving.length ? serving : events;
  const preferred = candidates.find((event) => event.id === preferredId);
  const byDate = homeEvents(candidates, null);
  const closest = byDate.toSorted((left, right) =>
    eventDistance(left, location) - eventDistance(right, location))[0];

  return closest && Number.isFinite(eventDistance(closest, location))
    ? closest
    : preferred || byDate[0];
}
