import js from '@eslint/js'
import globals from 'globals'
import reactHooks from 'eslint-plugin-react-hooks'
import reactRefresh from 'eslint-plugin-react-refresh'
import tseslint from 'typescript-eslint'
import { defineConfig, globalIgnores } from 'eslint/config'

export default defineConfig([
  globalIgnores(['dist']),
  {
    files: ['**/*.{ts,tsx}'],
    extends: [
      js.configs.recommended,
      tseslint.configs.recommended,
      reactHooks.configs.flat.recommended,
      reactRefresh.configs.vite,
    ],
    languageOptions: {
      ecmaVersion: 2020,
      globals: globals.browser,
    },
    rules: {
      /* M0 #983. The CSP is `script-src 'self'` and the briefing is Markdown, so the way that gets
       * undone is not a new <script> tag -- it is a plugin that turns Markdown back into raw HTML.
       * `rehype-raw` is the usual one, and it is usually added by somebody making a legitimate
       * formatting request work.
       *
       * A rule rather than a review note, because M1 brings Markdown rendering and the person adding
       * it will not have read this issue. The build has to be the thing that says no.
       *
       * This catches the IMPORT; csp-guard.test.ts catches it arriving in package.json or a script
       * tag reaching index.html, which an import rule cannot see. */
      'no-restricted-imports': ['error', {
        paths: [
          { name: 'rehype-raw',
            message: 'rehype-raw renders raw HTML from Markdown and defeats script-src self (#983).' },
          { name: 'react-markdown/lib/ast-to-react',
            message: 'Reaching into react-markdown internals bypasses the sanitising path (#983).' },
        ],
        patterns: [
          { group: ['rehype-raw/*'],
            message: 'rehype-raw renders raw HTML from Markdown and defeats script-src self (#983).' },
        ],
      }],
      /* dangerouslySetInnerHTML is the same hole without a dependency. */
      'no-restricted-syntax': ['error', {
        selector: 'JSXAttribute[name.name="dangerouslySetInnerHTML"]',
        message: 'dangerouslySetInnerHTML injects unsanitised HTML and defeats the CSP (#983).',
      }],
    },
  },
  /* The vendored Tracking map editor (#1028). It is Tracking's code as it is, so Planning's style of
   * hook dependencies is not enforced on it: "fixing" it here would make the next copy from Tracking a
   * merge instead of a copy. The security rules above still apply to it. */
  {
    files: ['src/vendor/**/*.{ts,tsx}'],
    rules: {
      'react-hooks/exhaustive-deps': 'off',
    },
    linterOptions: { reportUnusedDisableDirectives: 'off' },
  },
])
