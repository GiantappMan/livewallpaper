"use client";

import { useEffect, useRef, useState } from "react";
import { usePathname } from "next/navigation";
import { useAtom, useAtomValue } from "jotai";
import { Search, X } from "lucide-react";
import {
  MinusIcon,
  Square2StackIcon,
  StopIcon,
  XMarkIcon,
} from "@heroicons/react/24/outline";
import shellApi from "@/lib/client/shell";
import { cn } from "@/lib/utils";
import { langDictAtom } from "@/atoms/lang";
import {
  localFilterTabsAtom,
  localHasWallpapersAtom,
  localSearchQueryAtom,
  localTypeFilterAtom,
} from "@/atoms/local-filter";

//自绘标题栏：顶栏为拖拽区（-webkit-app-region，配合 ShellWindow 的
//msWebView2EnableDraggableRegions 浏览器参数），窗口按钮与本地搜索区标记 no-drag
export function TitleBar({ lang }: { lang?: string }) {
  const [maximized, setMaximized] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);
  const pathname = usePathname();
  const dictionary = useAtomValue(langDictAtom);
  const [searchQuery, setSearchQuery] = useAtom(localSearchQueryAtom);
  const [typeFilter, setTypeFilter] = useAtom(localTypeFilterAtom);
  const filterTabs = useAtomValue(localFilterTabsAtom);
  const hasWallpapers = useAtomValue(localHasWallpapersAtom);
  const searchInputRef = useRef<HTMLInputElement>(null);
  const searchBoxRef = useRef<HTMLDivElement>(null);

  const isLocalPage = lang ? pathname === `/${lang}` || pathname === `/${lang}.html` : false;
  const isFiltering = typeFilter !== "all" || searchQuery.trim().length > 0;
  const showSearch = isLocalPage && hasWallpapers;

  useEffect(() => {
    shellApi.onWindowStateChanged((state) => {
      setMaximized(state === "Maximized");
    });
  }, []);

  // Ctrl+F 在本地壁纸页直接唤起标题栏搜索；点击外部且未筛选时自动收起
  useEffect(() => {
    if (!showSearch) {
      setSearchOpen(false);
      return;
    }
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "f") {
        e.preventDefault();
        setSearchOpen(true);
        requestAnimationFrame(() => searchInputRef.current?.focus());
      } else if (e.key === "Escape" && (searchOpen || isFiltering)) {
        if (isFiltering) {
          setSearchQuery("");
          setTypeFilter("all");
        } else {
          setSearchOpen(false);
        }
      }
    };
    const onMouseDown = (e: MouseEvent) => {
      if (!searchOpen || isFiltering) return;
      if (searchBoxRef.current && !searchBoxRef.current.contains(e.target as Node)) {
        setSearchOpen(false);
      }
    };
    window.addEventListener("keydown", onKeyDown);
    window.addEventListener("mousedown", onMouseDown);
    return () => {
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("mousedown", onMouseDown);
    };
  }, [showSearch, searchOpen, isFiltering, setSearchQuery, setTypeFilter]);

  const toggleMaximize = () => {
    if (maximized) shellApi.restoreWindow();
    else shellApi.maximizeWindow();
  };

  const btn =
    "flex h-[44px] w-11 items-center justify-center text-slate-400 transition-colors hover:bg-foreground/10 hover:text-foreground";

  return (
    <div
      className="sticky top-0 z-50 flex h-[44px] shrink-0 select-none items-center justify-between border-b border-border/60 dark:border-white/[0.08] bg-background/95 dark:bg-[#09090b] ps-[18px]"
      style={{ WebkitAppRegion: "drag" } as React.CSSProperties}
    >
      <div className="flex shrink-0 items-center gap-2.5">
        <img src="/logo.png" alt="" className="h-5 w-5" draggable={false} />
        <span className="text-[15px] font-semibold tracking-tight text-foreground dark:text-slate-200">
          {dictionary?.["common"]?.app_name || "Giantapp Wallpaper 3"}
        </span>
      </div>

      <div className="flex h-full items-center gap-2">
        {/* 本地壁纸搜索与类型筛选：直接嵌在标题栏空白处，零遮挡、零额外占高 */}
        {showSearch && (
          <div
            ref={searchBoxRef}
            className="flex items-center me-1"
            style={{ WebkitAppRegion: "no-drag" } as React.CSSProperties}
          >
            {searchOpen || isFiltering ? (
              <div className="flex items-center gap-1 rounded-full border border-border/80 dark:border-white/15 bg-foreground/[0.04] dark:bg-white/[0.05] px-1.5 py-0.5">
                <div className="flex items-center gap-0.5">
                  {filterTabs.map((tab) => {
                    const active = typeFilter === tab.value;
                    return (
                      <button
                        key={String(tab.value)}
                        type="button"
                        onClick={() => setTypeFilter(tab.value)}
                        className={cn(
                          "inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[11px] font-medium transition-colors",
                          active
                            ? "bg-primary text-primary-foreground"
                            : "text-muted-foreground hover:bg-foreground/[0.08] hover:text-foreground"
                        )}
                      >
                        <span>{tab.label}</span>
                        <span className={cn("text-[10px] tabular-nums", active ? "opacity-80" : "opacity-55")}>
                          {tab.count}
                        </span>
                      </button>
                    );
                  })}
                </div>
                <div className="mx-1 h-3.5 w-px bg-border/80 dark:bg-white/15" />
                <div className="relative flex items-center">
                  <Search className="pointer-events-none absolute start-2 h-3 w-3 text-muted-foreground" />
                  <input
                    ref={searchInputRef}
                    type="text"
                    value={searchQuery}
                    onChange={(e) => setSearchQuery(e.target.value)}
                    placeholder={dictionary?.["local"]?.search_placeholder || "Search..."}
                    className="h-6 w-[150px] rounded-full bg-transparent ps-6 pe-2 text-xs text-foreground placeholder:text-muted-foreground focus:outline-none"
                  />
                </div>
                <button
                  type="button"
                  onClick={() => {
                    setSearchQuery("");
                    setTypeFilter("all");
                    setSearchOpen(false);
                  }}
                  className="flex h-6 w-6 items-center justify-center rounded-full text-muted-foreground hover:bg-foreground/10 hover:text-foreground transition-colors"
                  title={dictionary?.["local"]?.clear_filter || "Close"}
                  aria-label={dictionary?.["local"]?.clear_filter || "Close"}
                >
                  <X className="h-3.5 w-3.5" />
                </button>
              </div>
            ) : (
              <button
                type="button"
                onClick={() => {
                  setSearchOpen(true);
                  requestAnimationFrame(() => searchInputRef.current?.focus());
                }}
                title={`${dictionary?.["local"]?.search_placeholder || "Search"} (Ctrl+F)`}
                aria-label={dictionary?.["local"]?.search_placeholder || "Search"}
                className="flex h-8 w-8 items-center justify-center rounded-lg text-slate-400 transition-colors hover:bg-foreground/10 hover:text-foreground"
              >
                <Search className="h-4 w-4" />
              </button>
            )}
          </div>
        )}

        <div
          className="flex h-full items-center"
          style={{ WebkitAppRegion: "no-drag" } as React.CSSProperties}
        >
          <button
            className={btn}
            title={dictionary?.["common"]?.minimize || "Minimize"}
            aria-label={dictionary?.["common"]?.minimize || "Minimize"}
            onClick={() => shellApi.minimizeWindow()}
          >
            <MinusIcon className="h-4 w-4" />
          </button>
          <button
            className={btn}
            title={
              maximized
                ? dictionary?.["common"]?.restore || "Restore"
                : dictionary?.["common"]?.maximize || "Maximize"
            }
            aria-label={
              maximized
                ? dictionary?.["common"]?.restore || "Restore"
                : dictionary?.["common"]?.maximize || "Maximize"
            }
            onClick={toggleMaximize}
          >
            {maximized ? <StopIcon className="h-4 w-4" /> : <Square2StackIcon className="h-4 w-4" />}
          </button>
          <button
            className="flex h-[44px] w-11 items-center justify-center text-slate-400 transition-colors hover:bg-red-500/90 hover:text-white"
            title={dictionary?.["common"]?.close || "Close"}
            aria-label={dictionary?.["common"]?.close || "Close"}
            onClick={() => shellApi.closeWindow()}
          >
            <XMarkIcon className="h-4 w-4" />
          </button>
        </div>
      </div>
    </div>
  );
}
