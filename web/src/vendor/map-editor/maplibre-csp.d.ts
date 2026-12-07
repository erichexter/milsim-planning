// MapLibre's CSP build is the same API as the main package; it ships no typings of its own.
declare module 'maplibre-gl/dist/maplibre-gl-csp' {
  import maplibregl from 'maplibre-gl'
  export default maplibregl
}
