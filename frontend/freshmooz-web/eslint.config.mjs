import nextVitals from 'eslint-config-next/core-web-vitals'

export default [
  ...nextVitals,
  { ignores: ['.next-local/**'] },
  {
    files: ['**/*.{js,jsx,mjs,ts,tsx}'],
    rules: {
      '@next/next/no-img-element': 'off',
      // Report React Compiler diagnostics while the existing application runs without the compiler.
      'react-hooks/refs': 'warn',
      'react-hooks/set-state-in-effect': 'warn',
      'react-hooks/static-components': 'warn',
    },
  },
]
