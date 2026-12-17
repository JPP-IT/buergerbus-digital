import js from '@eslint/js'
import globals from 'globals'
import reactHooks from 'eslint-plugin-react-hooks'
import reactRefresh from 'eslint-plugin-react-refresh'
import tseslint from 'typescript-eslint'
import { defineConfig, globalIgnores } from 'eslint/config'

// German text shown to users must use real umlauts. The first pattern finds text that
// was saved in the wrong encoding ("Ã¼" instead of "ü", "â€“" instead of "–"). The
// second finds common words written with "ue", "ae" or "oe" ("ungueltig" instead of
// "ungültig") or with "ss" instead of "ß" ("schliessen"). It only looks at text with a space, so API values such as 'Rueckfahrt'
// or 'geaendertAm' stay allowed.
const brokenEncoding = String.raw`[ÂÃâ][\u0080-¿ŒœŠšŸŽžƒˆ˜–-›€™]|ð[\u009fŸ]|\ufffd`
const asciiUmlautWords = String.raw`^(?=[\s\S]*\s)[\s\S]*\b\w*(?:fuer|ueber|zurueck|moeglich|koenn|muess|aender|loesch|pruef|waehl|gueltig|kapazitaet|schaeden|faellig|naechst|spaeter|oeffn|fahrgaest|bestaetig|fuehr|zaehl|hoechst|groess|maessig|gemaess|taeglich|woechentlich|schliess)`
const umlautRule = (pattern, flags = '') => [
  `Literal[value=/${pattern}/${flags}]`,
  `TemplateElement[value.raw=/${pattern}/${flags}]`,
  `JSXText[value=/${pattern}/${flags}]`,
]
const umlautMessages = [
  ...umlautRule(brokenEncoding).map((selector) => ({
    selector,
    message: 'Text in falscher Kodierung (z. B. "Ã¼" statt "ü"). Datei als UTF-8 speichern und den Text korrigieren.',
  })),
  ...umlautRule(asciiUmlautWords, 'i').map((selector) => ({
    selector,
    message: 'Umlaut als "ue", "ae" oder "oe" oder "ß" als "ss" geschrieben. Bitte "ü", "ä", "ö" oder "ß" verwenden.',
  })),
]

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
    rules: {
      'react-hooks/set-state-in-effect': 'off',
      'react-refresh/only-export-components': 'off',
      'no-unsafe-finally': 'off',
      'no-restricted-syntax': ['error', ...umlautMessages],
    },
    languageOptions: {
      globals: globals.browser,
    },
  },
])
