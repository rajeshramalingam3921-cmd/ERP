import { dirname } from "path";
import { fileURLToPath } from "url";
import { FlatCompat } from "@eslint/eslintrc";

const __filename = fileURLToPath(import.meta.url);
const __dirname = dirname(__filename);

const compat = new FlatCompat({
  baseDirectory: __dirname,
});

const eslintConfig = [
  ...compat.extends("next/core-web-vitals", "next/typescript"),
  {
    // See src/components/Link.tsx: a prefetching link can leave the wrong page on screen when two links are clicked quickly.
    files: ["src/**/*.tsx"],
    ignores: ["src/components/Link.tsx"],
    rules: { "no-restricted-imports": ["error", { name: "next/link", message: 'Use Link from "@/components/Link".' }] },
  },
  {
    ignores: [
      "node_modules/**",
      ".next/**",
      "out/**",
      "build/**",
      "next-env.d.ts",
    ],
  },
];

export default eslintConfig;
