import { createTheme, type ThemeMode } from "@openuidev/react-ui";

export type WidgetThemeId = "crystal" | "smoke" | "ice" | "emerald" | "sand";

export interface WidgetThemeDef {
  id: WidgetThemeId;
  name: string;
  mode: ThemeMode;
  swatch: string;
  shellBg: string;
  borderColor: string;
  textColor: string;
  cardTint: number;
  cardBlur: number;
  cardTintColor: string;
  cardBorderColor: string;
  cardBorderAlpha: number;
  openUiTheme: ReturnType<typeof createTheme>;
}

export function normalizeThemeId(raw?: string | null): WidgetThemeId {
  switch ((raw || "").trim().toLowerCase()) {
    case "crystal":
    case "obsidian":
    case "glass":
    case "transparent":
      return "crystal";
    case "smoke":
    case "dark":
    case "indigo":
      return "smoke";
    case "ice":
    case "clear":
    case "light":
    case "frosted":
      return "ice";
    case "emerald":
    case "green":
    case "sage":
      return "emerald";
    case "sand":
    case "amber":
    case "warm":
      return "sand";
    default:
      return "crystal";
  }
}

const APPLE_CHART_PALETTE = [
  "#38bdf8", // Sky Ice
  "#34d399", // Emerald
  "#fbbf24", // Warm Amber
  "#fb7185", // Coral Rose
  "#2dd4bf", // Teal Mint
  "#f97316", // Tangerine
  "#60a5fa", // Azure
  "#a3e635", // Lime
];

export const WIDGET_THEMES: Record<WidgetThemeId, WidgetThemeDef> = {
  crystal: {
    id: "crystal",
    name: "Matte Dark",
    mode: "dark",
    swatch: "#111216",
    shellBg: "rgba(16, 17, 20, 0.85)",
    borderColor: "rgba(255, 255, 255, 0.11)",
    textColor: "#f4f4f5",
    cardTint: 0.85,
    cardBlur: 1.5,
    cardTintColor: "#101114",
    cardBorderColor: "#ffffff",
    cardBorderAlpha: 0.12,
    openUiTheme: createTheme({
      background: "transparent",
      foreground: "rgba(255, 255, 255, 0.045)",
      textNeutralPrimary: "#f4f4f5",
      textNeutralSecondary: "rgba(244, 244, 245, 0.68)",
      interactiveAccentDefault: "#38bdf8",
      interactiveAccentHover: "#7dd3fc",
      borderDefault: "rgba(255, 255, 255, 0.10)",
      radiusM: "16px",
      defaultChartPalette: APPLE_CHART_PALETTE,
    }),
  },
  smoke: {
    id: "smoke",
    name: "Deep Black Glass",
    mode: "dark",
    swatch: "#111111",
    shellBg: "rgba(0, 0, 0, 0.52)",
    borderColor: "rgba(255, 255, 255, 0.18)",
    textColor: "#ffffff",
    cardTint: 0.52,
    cardBlur: 5,
    cardTintColor: "#000000",
    cardBorderColor: "#ffffff",
    cardBorderAlpha: 0.22,
    openUiTheme: createTheme({
      background: "transparent",
      foreground: "rgba(0, 0, 0, 0.36)",
      textNeutralPrimary: "#ffffff",
      textNeutralSecondary: "rgba(255, 255, 255, 0.74)",
      interactiveAccentDefault: "#38bdf8",
      interactiveAccentHover: "#7dd3fc",
      borderDefault: "rgba(255, 255, 255, 0.12)",
      radiusM: "16px",
      defaultChartPalette: APPLE_CHART_PALETTE,
    }),
  },
  ice: {
    id: "ice",
    name: "Frosted Ice",
    mode: "light",
    swatch: "#f4f6f9",
    shellBg: "rgba(255, 255, 255, 0.78)",
    borderColor: "rgba(255, 255, 255, 0.85)",
    textColor: "#0f172a",
    cardTint: 0.82,
    cardBlur: 3,
    cardTintColor: "#ffffff",
    cardBorderColor: "#ffffff",
    cardBorderAlpha: 0.55,
    openUiTheme: createTheme({
      background: "transparent",
      foreground: "rgba(255,255,255,0.52)",
      textNeutralPrimary: "#0f172a",
      textNeutralSecondary: "#475569",
      interactiveAccentDefault: "#0284c7",
      interactiveAccentHover: "#0369a1",
      borderDefault: "rgba(15,23,42,0.10)",
      radiusM: "16px",
      defaultChartPalette: ["#0284c7", "#059669", "#d97706", "#e11d48", "#0d9488", "#ea580c", "#2563eb", "#65a30d"],
    }),
  },
  emerald: {
    id: "emerald",
    name: "Black Emerald",
    mode: "dark",
    swatch: "#10b981",
    shellBg: "rgba(0, 14, 9, 0.24)",
    borderColor: "rgba(167,243,208,0.22)",
    textColor: "#ecfdf5",
    cardTint: 0.24,
    cardBlur: 4,
    cardTintColor: "#000c08",
    cardBorderColor: "#a7f3d0",
    cardBorderAlpha: 0.24,
    openUiTheme: createTheme({
      background: "transparent",
      foreground: "rgba(0,0,0,0.28)",
      textNeutralPrimary: "#ecfdf5",
      textNeutralSecondary: "rgba(209,250,229,0.74)",
      interactiveAccentDefault: "#34d399",
      interactiveAccentHover: "#6ee7b7",
      borderDefault: "rgba(167,243,208,0.14)",
      radiusM: "16px",
      defaultChartPalette: APPLE_CHART_PALETTE,
    }),
  },
  sand: {
    id: "sand",
    name: "Black Amber",
    mode: "dark",
    swatch: "#f59e0b",
    shellBg: "rgba(12, 8, 2, 0.24)",
    borderColor: "rgba(253,230,138,0.22)",
    textColor: "#fffbeb",
    cardTint: 0.24,
    cardBlur: 4,
    cardTintColor: "#0c0802",
    cardBorderColor: "#fde68a",
    cardBorderAlpha: 0.24,
    openUiTheme: createTheme({
      background: "transparent",
      foreground: "rgba(0,0,0,0.28)",
      textNeutralPrimary: "#fffbeb",
      textNeutralSecondary: "rgba(254,243,199,0.74)",
      interactiveAccentDefault: "#f59e0b",
      interactiveAccentHover: "#fbbf24",
      borderDefault: "rgba(253,230,138,0.14)",
      radiusM: "16px",
      defaultChartPalette: APPLE_CHART_PALETTE,
    }),
  },
};
