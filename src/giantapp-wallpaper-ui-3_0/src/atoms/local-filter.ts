import { atom } from "jotai";
import type { WallpaperType } from "@/lib/client/types/wallpaper";

export interface LocalFilterTab {
  value: WallpaperType | "all";
  label: string;
  count: number;
}

export const localSearchQueryAtom = atom<string>("");
export const localTypeFilterAtom = atom<WallpaperType | "all">("all");
export const localFilterTabsAtom = atom<LocalFilterTab[]>([]);
export const localHasWallpapersAtom = atom<boolean>(false);
