# zxing-wasm (reader build)

Tara's barcode and QR reader (issue 16b, K10). Vendored by hand: no npm, no CDN. `wwwroot/js/scan.js` imports
`reader/index.js` and points the module's `locateFile` at `reader/zxing_reader.wasm`, so the default jsDelivr address in
`share.js` is never used.

- Package: `zxing-wasm` (npm), version **3.1.9** (the `latest` tag on the download date), licence MIT.
- Source: https://registry.npmjs.org/zxing-wasm/-/zxing-wasm-3.1.9.tgz
  - tarball SHA-1 `141e2ecf588b375f162d9ddbfe4291ea2e3f4b5a` and SHA-512 integrity
    `sha512-JcAPYEebzxAg739eg3d3x9CQEFFDL/kjeFExjAT976w2ULqdOz5spxSZhi+QC/Ge8vF6Q8jGHhNsjGtoNSeu/Q==`, both as the registry lists them.
- Downloaded: 2026-12-16.
- Built from zxing-cpp commit `16f1d281f280700abb73ea14b16f6af197a98a09` (the package's `ZXING_CPP_COMMIT`).

| File here | From the package | SHA-256 |
|---|---|---|
| `reader/index.js` | `dist/es/reader/index.js` | `c22e2ef77f107112c4859cd08eeaa00a8df755dbc5c18ce09822372dd6a5f103` |
| `share.js` | `dist/es/share.js` | `3fda73084acfcc32c2c8f70553744b9445735f5187b60332ea256a462a148824` |
| `reader/zxing_reader.wasm` | `dist/reader/zxing_reader.wasm` | `98354cd653ca45dd875673c34ab4b0e995672f3eda758d6ab79a1ed8b77811f1` |
| `LICENSE` | `LICENSE` (zxing-wasm, MIT) | `fb506e4ade12d7a9efa67c9d76a9a28c8e15d347ca49a69e48e29b40b34ad2ab` |

The `.wasm` hash equals the package's own `ZXING_WASM_SHA256`. The files keep their published bytes (`.gitattributes`:
`wwwroot/lib/** -text`).

## Licences

- zxing-wasm: MIT, `LICENSE` here.
- zxing-cpp, compiled into `zxing_reader.wasm`: Apache License 2.0, `LICENSE-zxing-cpp` here. The npm package does not
  ship that file; it was taken on 2026-12-17 from
  https://raw.githubusercontent.com/zxing-cpp/zxing-cpp/16f1d281f280700abb73ea14b16f6af197a98a09/LICENSE
  (SHA-256 `c6596eb7be8581c18be736c846fb9173b69eccf6ef94c5135893ec56bd92ba08`). zxing-cpp has no NOTICE file at that commit.

## Updating

Download the new tarball from the registry into an empty folder, check its integrity against the registry, copy the same
four files, take zxing-cpp's `LICENSE` at the new `ZXING_CPP_COMMIT` (five files in all), and update the version, the
dates and every hash above.
