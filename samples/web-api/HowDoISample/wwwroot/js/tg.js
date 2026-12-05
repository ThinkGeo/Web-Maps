// What every sample page shares: a MapLibre map on a ThinkGeo Cloud basemap, the overlays the
// server serves, and a few small tools. A page lives at samples/<name>.html; the server's
// routes are one level up.

export const root = new URL('../', location.href).href;
export const apiKey = 'PIbGd76RyHKod99KptWTeb-Jg9JUPEPUBFD3SZJYLDE~';

const R = 6378137;
/** Web Mercator meters to [lng, lat]. The samples give their places in meters, as the SDK does. */
export const toLngLat = (x, y) => [x / R * 180 / Math.PI, (2 * Math.atan(Math.exp(y / R)) - Math.PI / 2) * 180 / Math.PI];
/** [lng, lat] to Web Mercator meters. */
export const toMeters = (lng, lat) => [lng * Math.PI / 180 * R, Math.log(Math.tan(Math.PI / 4 + lat * Math.PI / 360)) * R];
/** The ThinkGeo scale ladder: zoom level 1 is the world in 512 pixels, as the default ZoomLevelSet has it, halving per level. That is MapLibre's zoom 0. */
const scaleAtZoomZero = 295295895.35;
/** MapLibre's zoom for a map scale, and back; and the meters one pixel covers at a scale or a zoom. */
export const zoomForScale = (scale) => Math.log2(scaleAtZoomZero / scale);
export const scaleForZoom = (zoom) => scaleAtZoomZero / 2 ** zoom;
export const resolutionForScale = (scale) => scale * 0.0254 / 96;
export const resolutionForZoom = (zoom) => resolutionForScale(scaleForZoom(zoom));
/** A LngLatBounds as minx,miny,maxx,maxy in degrees, the form the server's routes take. */
export const bboxOf = (map) => { const b = map.getBounds(); return [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(v => v.toFixed(6)).join(','); };
/**
 * The map: a ThinkGeo Cloud vector basemap (light, dark, or none), centred in meters at a
 * ThinkGeo zoom level.
 * The cloud's tiles are asked for with a {key} placeholder in their address; the map fills it.
 */
export function createMap({ container = 'map', center = [-10777700, 3912400], zoom = 12, basemap = 'light', bearing = 0, pitch = 0, background = '#DDE8F0', maxZoom = 20, preserveDrawingBuffer = false } = {}) {
    // The zoom is a ThinkGeo zoom level, the ladder the other galleries count on; MapLibre's is one less.
    const style = basemap
        ? `https://cdn.thinkgeo.com/worldstreets-gl-styles/1.0.0/${basemap}.json`
        : { version: 8, glyphs: 'https://cdn.thinkgeo.com/glyphs/1.0.0/{fontstack}/{range}.pbf', sources: {}, layers: [{ id: 'background', type: 'background', paint: { 'background-color': background } }] };
    const map = new maplibregl.Map({
        container, style, center: toLngLat(center[0], center[1]), zoom: zoom - 1, bearing, pitch, maxZoom, attributionControl: false, preserveDrawingBuffer,
        transformRequest: (url) => ({ url: url.replace('{key}', apiKey).replace('%7Bkey%7D', apiKey) }),
    });
    map.addControl(new maplibregl.AttributionControl({ compact: true }));
    // The map's own loaded() drops back to false while tiles are in flight; this stays true.
    map.once('load', () => { map.tgLoaded = true; });
    window.map = map;   // handy in the console
    map.once('load', () => fallbackTextFonts(map));
    return map;
}

/** Resolves once the map's style is ready to take sources and layers. */
export const ready = (map) => map.tgLoaded || map.loaded() ? Promise.resolve() : new Promise(resolve => map.once('load', resolve));

// The glyph server has Noto Sans, Regular and Bold, and no other face; a style that names another
// stack, or none, would draw no label at all.
function fallbackTextFonts(map) {
    for (const layer of map.getStyle().layers) {
        if (layer.type !== 'symbol') continue;
        const font = map.getLayoutProperty(layer.id, 'text-font');
        if (font === undefined && map.getLayoutProperty(layer.id, 'text-field') !== undefined) {
            map.setLayoutProperty(layer.id, 'text-font', ['Noto Sans Regular']);
        }
    }
}

function fontOf(layer) {
    const layout = layer.layout || (layer.layout = {});
    if (layer.type !== 'symbol' || layout['text-field'] === undefined) return;
    const font = layout['text-font'];
    if (font === undefined) { layout['text-font'] = ['Noto Sans Regular']; return; }
    if (Array.isArray(font)) layout['text-font'] = font.map(name => typeof name === 'string' && !/^Noto Sans (Regular|Bold)$/.test(name) ? 'Noto Sans ' + (/bold|black|heavy|semibold/i.test(name) ? 'Bold' : 'Regular') : name);
}

/**
 * A whole style document made fit for the map: glyphs from ThinkGeo's server when it names
 * none, and every label in a face that server has.
 */
export function normalizeStyle(style) {
    style.version = style.version || 8;
    style.glyphs = 'https://cdn.thinkgeo.com/glyphs/1.0.0/{fontstack}/{range}.pbf';
    for (const layer of style.layers) fontOf(layer);
    return style;
}

/** Features the page holds itself - results of a query, shapes it drew - as a GeoJSON source under the layers given. */
export function geojsonOverlay(map, id, layers, data, { before } = {}) {
    data = data || { type: 'FeatureCollection', features: [] };
    map.addSource(id, { type: 'geojson', data });
    let ids = [];
    const put = (newLayers) => {
        for (const old of ids) if (map.getLayer(old)) map.removeLayer(old);
        ids = [];
        newLayers.forEach((layer, i) => {
            const copy = JSON.parse(JSON.stringify(layer));
            copy.id = copy.id || `${id}-${i}`;
            copy.source = id;
            fontOf(copy);
            map.addLayer(copy, before);
            ids.push(copy.id);
        });
    };
    put(layers);
    const handle = {
        data,
        setData: (fc) => { handle.data = fc; map.getSource(id).setData(fc || { type: 'FeatureCollection', features: [] }); },
        setLayers: put,
        clear: () => handle.setData({ type: 'FeatureCollection', features: [] }),
    };
    return handle;
}

/**
 * The map's view as a north-up box of the screen's size about its centre, in degrees: what the
 * server draws an export or a print for. The map's own bounds grow when it is turned or tilted, and a
 * scale read off them would be the scale of a bigger map.
 */
export function viewBox(map, w, h) {
    const c = map.getCenter(), [x, y] = toMeters(c.lng, c.lat), r = resolutionForZoom(map.getZoom());
    const sw = toLngLat(x - r * w / 2, y - r * h / 2), ne = toLngLat(x + r * w / 2, y + r * h / 2);
    return [sw[0], sw[1], ne[0], ne[1]].map(v => v.toFixed(6)).join(',');
}

/** A popup at a place, with HTML in it. */
export function popup(map, lngLat, html, { offset = 12 } = {}) {
    return new maplibregl.Popup({ offset, closeButton: true }).setLngLat(lngLat).setHTML(html).addTo(map);
}

/**
 * Drawing on the map: a point is one click; a line or polygon is clicks for the vertices, and a
 * click on the last vertex again - or on the first, closing a polygon - or a double click to
 * finish. A tap works as a click; a touch screen sends no double click, so the last vertex is
 * how a finger finishes. What is being drawn shows as it goes; done(feature) gets the shape as
 * GeoJSON. Returns a function that cancels.
 */
export function draw(map, mode, done) {
    const id = '__drawing';
    if (!map.getSource(id)) {
        map.addSource(id, { type: 'geojson', data: { type: 'FeatureCollection', features: [] } });
        map.addLayer({ id: id + '-fill', type: 'fill', source: id, filter: ['==', ['geometry-type'], 'Polygon'], paint: { 'fill-color': 'rgba(30,90,220,0.15)' } });
        map.addLayer({ id: id + '-line', type: 'line', source: id, paint: { 'line-color': '#1E5ADC', 'line-width': 2, 'line-dasharray': [2, 2] } });
        map.addLayer({ id: id + '-pt', type: 'circle', source: id, filter: ['==', ['geometry-type'], 'Point'], paint: { 'circle-radius': 5, 'circle-color': '#1E5ADC', 'circle-stroke-color': '#fff', 'circle-stroke-width': 2 } });
    }
    const vertices = [];
    const show = (cursor) => {
        const pts = cursor ? vertices.concat([cursor]) : vertices;
        const features = [];
        if (mode === 'polygon' && pts.length >= 3) features.push({ type: 'Feature', geometry: { type: 'Polygon', coordinates: [pts.concat([pts[0]])] }, properties: {} });
        else if (pts.length >= 2) features.push({ type: 'Feature', geometry: { type: 'LineString', coordinates: pts }, properties: {} });
        for (const p of vertices) features.push({ type: 'Feature', geometry: { type: 'Point', coordinates: p }, properties: {} });
        map.getSource(id).setData({ type: 'FeatureCollection', features });
    };
    let finished = false;
    const finish = () => {
        if (finished) return;
        finished = true;
        cancel();
        if (mode === 'point') return done({ type: 'Feature', geometry: { type: 'Point', coordinates: vertices[0] }, properties: {} });
        if (mode === 'line' && vertices.length >= 2) return done({ type: 'Feature', geometry: { type: 'LineString', coordinates: vertices }, properties: {} });
        if (mode === 'polygon' && vertices.length >= 3) return done({ type: 'Feature', geometry: { type: 'Polygon', coordinates: [vertices.concat([vertices[0]])] }, properties: {} });
    };
    // Within a dozen pixels of a vertex is on it.
    const on = (vertex, e) => { const p = map.project(vertex); return Math.hypot(p.x - e.point.x, p.y - e.point.y) <= 12; };
    const onClick = (e) => {
        const enough = vertices.length >= (mode === 'polygon' ? 3 : 2);
        if (enough && (on(vertices[vertices.length - 1], e) || (mode === 'polygon' && on(vertices[0], e)))) return finish();
        vertices.push([e.lngLat.lng, e.lngLat.lat]);
        show();
        if (mode === 'point') finish();
    };
    const onMove = (e) => { if (vertices.length) show([e.lngLat.lng, e.lngLat.lat]); };
    const onDouble = (e) => { e.preventDefault(); finish(); };
    const cancel = () => {
        map.off('click', onClick); map.off('mousemove', onMove); map.off('dblclick', onDouble);
        map.getCanvas().style.cursor = '';
        map.doubleClickZoom.enable();
        map.getSource(id).setData({ type: 'FeatureCollection', features: [] });
    };
    map.doubleClickZoom.disable();
    map.getCanvas().style.cursor = 'crosshair';
    map.on('click', onClick); map.on('mousemove', onMove); map.on('dblclick', onDouble);
    return cancel;
}

/** GET a route of the server, as JSON. */
export async function get(path) {
    const response = await fetch(root + path);
    if (!response.ok) throw new Error(await response.text() || response.statusText);
    return response.json();
}

/** POST JSON to a route of the server, and read JSON back. */
export async function post(path, body) {
    const response = await fetch(root + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body || {}) });
    if (!response.ok) throw new Error(await response.text() || response.statusText);
    return response.json();
}

/** Zooms the map to an extent given as [minx, miny, maxx, maxy] in degrees. */
export function fit(map, bounds, padding = 20) {
    map.fitBounds([[bounds[0], bounds[1]], [bounds[2], bounds[3]]], { padding, duration: 600 });
}

/** The status line under a control: a word about what is going on. */
export function say(element, text, ok = true) {
    element.textContent = text;
    element.style.color = ok ? '#555' : 'firebrick';
}
