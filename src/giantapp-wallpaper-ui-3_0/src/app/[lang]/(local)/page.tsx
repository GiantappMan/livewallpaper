"use client";

import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton";
import { useMounted } from "@/hooks/use-mounted";
import api from "@/lib/client/api";
import { Wallpaper, WallpaperType, getWallpaperTypeString } from "@/lib/client/types/wallpaper";
import { Screen } from "@/lib/client/types/screen";
import { useCallback, useEffect, useMemo, useRef, useState, use } from "react";
import { ToolBar } from "./_components/tool-bar/index";
import { toast } from "sonner"
import Link from "next/link";
import { WallpaperDialog } from "./_components/wallpaper-dialog";
import { cn } from "@/lib/utils";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from "@/components/ui/alert-dialog"
import { SettingDialog } from "./_components/setting-dialog";
import { ContextMenu, ContextMenuContent, ContextMenuItem, ContextMenuTrigger } from "@/components/ui/context-menu";
import CreateWallpaperButton from "./_components/create-wallpaper-button";
import { HoverPreview } from "./_components/hover-preview";
import { getGlobal, type Locale } from "@/i18n-config";
import { WallpaperTypeIcon } from "@/components/wallpaper-type-icon";
import { useAtom, useAtomValue, useSetAtom } from "jotai";
import { playingStatusAtom } from "@/atoms/player";
import { langDictAtom } from "@/atoms/lang";
import {
  localFilterTabsAtom,
  localHasWallpapersAtom,
  localSearchQueryAtom,
  localTypeFilterAtom,
} from "@/atoms/local-filter";

const LocalPage = ({
  params,
}: {
  //next 15 起 params 为 Promise，客户端组件用 React.use() 解包；校验器约束 lang 为 string，运行时必为 Locale
  params: Promise<{ lang: string }>;
}) => {
  const lang = use(params).lang as Locale;
  const dictionary = useAtomValue(langDictAtom);
  const [wallpapers, setWallpapers] = useState<Wallpaper[] | null>();
  const [playingStatus, setPlayingStatus] = useAtom(playingStatusAtom);
  const [openCreateWallpaperDialog, setOpenCreateWallpaperDialog] = useState<boolean>(false);
  const [openSettingDialog, setOpenSettingDialog] = useState<boolean>(false);
  const [isAlertDialogOpen, setIsAlertDialogOpen] = useState<boolean>(false);

  //当前编辑的壁纸对象
  const [currentWallpaper, setCurrentWallpaper] = useState<Wallpaper | null>(null);
  const [refreshing, setRefreshing] = useState<boolean>(false);
  const [searchQuery, setSearchQuery] = useAtom(localSearchQueryAtom);
  const [typeFilter, setTypeFilter] = useAtom(localTypeFilterAtom);
  const setFilterTabs = useSetAtom(localFilterTabsAtom);
  const setHasWallpapers = useSetAtom(localHasWallpapersAtom);
  // 悬停预览：全局单实例 + 260ms 防抖，快速划过不触发解码
  const [previewKey, setPreviewKey] = useState<string | null>(null);
  const hoverTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const mounted = useMounted()

  const cancelHoverPreview = useCallback(() => {
    if (hoverTimerRef.current) {
      clearTimeout(hoverTimerRef.current);
      hoverTimerRef.current = null;
    }
    setPreviewKey(null);
  }, []);

  const scheduleHoverPreview = useCallback((key: string) => {
    if (hoverTimerRef.current) clearTimeout(hoverTimerRef.current);
    hoverTimerRef.current = setTimeout(() => {
      setPreviewKey(key);
    }, 260);
  }, []);

  useEffect(() => {
    return () => {
      if (hoverTimerRef.current) clearTimeout(hoverTimerRef.current);
    };
  }, []);

  // 弹窗打开时停止后台悬停预览
  useEffect(() => {
    if (openCreateWallpaperDialog || openSettingDialog || isAlertDialogOpen) {
      cancelHoverPreview();
    }
  }, [openCreateWallpaperDialog, openSettingDialog, isAlertDialogOpen, cancelHoverPreview]);

  const validWallpapers = useMemo(
    () => (wallpapers ?? []).filter((w): w is Wallpaper => Boolean(w?.fileUrl)),
    [wallpapers]
  );

  const typeCounts = useMemo(() => {
    const counts = new Map<WallpaperType, number>();
    for (const w of validWallpapers) {
      const t = w.meta?.type;
      if (t !== undefined) counts.set(t, (counts.get(t) ?? 0) + 1);
    }
    return counts;
  }, [validWallpapers]);

  const filterTabs = useMemo(() => {
    const allTabs: { value: WallpaperType | "all"; label: string; count: number }[] = [
      { value: "all", label: dictionary["local"].filter_all || "All", count: validWallpapers.length },
      { value: WallpaperType.Video, label: dictionary["local"].wallpaper_type_video, count: typeCounts.get(WallpaperType.Video) ?? 0 },
      { value: WallpaperType.Img, label: dictionary["local"].wallpaper_type_img, count: typeCounts.get(WallpaperType.Img) ?? 0 },
      { value: WallpaperType.AnimatedImg, label: dictionary["local"].wallpaper_type_animated_img, count: typeCounts.get(WallpaperType.AnimatedImg) ?? 0 },
      { value: WallpaperType.Playlist, label: dictionary["local"].wallpaper_type_playlist, count: typeCounts.get(WallpaperType.Playlist) ?? 0 },
      { value: WallpaperType.Web, label: dictionary["local"].wallpaper_type_web, count: typeCounts.get(WallpaperType.Web) ?? 0 },
      { value: WallpaperType.Exe, label: dictionary["local"].wallpaper_type_exe, count: typeCounts.get(WallpaperType.Exe) ?? 0 },
    ];
    return allTabs.filter((t) => t.value === "all" || t.count > 0);
  }, [dictionary, typeCounts, validWallpapers.length]);

  useEffect(() => {
    setFilterTabs(filterTabs);
    setHasWallpapers(validWallpapers.length > 0);
  }, [filterTabs, validWallpapers.length, setFilterTabs, setHasWallpapers]);

  const isFiltering = typeFilter !== "all" || searchQuery.trim().length > 0;

  const filteredWallpapers = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    return validWallpapers.filter((w) => {
      if (typeFilter !== "all" && w.meta?.type !== typeFilter) return false;
      if (!q) return true;
      const title = (w.meta?.title || "").toLowerCase();
      const fileName = (w.fileName || "").toLowerCase();
      return title.includes(q) || fileName.includes(q);
    });
  }, [validWallpapers, typeFilter, searchQuery]);

  const refreshPlayingStatus = useCallback(async () => {
    const _playingStatus = await api.getPlayingStatus();
    if (_playingStatus.error) {
      toast.error(dictionary["local"].failed_to_get_current_wallpaper)
      console.log(_playingStatus.error)
      return;
    }
    setPlayingStatus(_playingStatus.data);
  }, [dictionary, setPlayingStatus]);

  const refresh = useCallback(async () => {
    setRefreshing(true);
    try {
      const res = await api.getWallpapers();
      if (res.error) {
        toast.error(dictionary["local"].failed_to_get_wallpaper_list)
        return;
      }

      await refreshPlayingStatus();

      //给coverUrl增加随即参数防止缓存
      res.data?.forEach((wallpaper) => {
        if (wallpaper.coverUrl) {
          wallpaper.coverUrl += `?t=${Date.now()}`;
        }
      })

      setWallpapers(res.data);
      // setScreens(screens.data);
      // setPlayingStatus(_playingStatus.data);
    } catch (e) {
      console.log(e)
      toast.error(dictionary["local"].failed_to_get_wallpaper_list)
    }
    finally {
      setRefreshing(false);
    }
  }, [dictionary, refreshPlayingStatus]);

  const showWallpaper = useCallback(async (wallpaper: Wallpaper, screen: Screen | null) => {
    if (isAlertDialogOpen) {
      return;
    }

    let screenIndex = playingStatus?.screens?.findIndex((s) => s.deviceName === screen?.deviceName);
    const allScreenIndexes = playingStatus?.screens?.map((_, index) => index);
    if (!allScreenIndexes)
      return;

    let screenIndexes = [];
    if (screenIndex === undefined || screenIndex < 0)
      screenIndexes = allScreenIndexes;
    else
      screenIndexes = [screenIndex];

    wallpaper.runningInfo.screenIndexes = screenIndexes;
    const res = await api.showWallpaper(wallpaper);
    if (res.error) {
      alert(res.error);
      return;
    }

    refreshPlayingStatus();
  }, [isAlertDialogOpen, playingStatus?.screens, refreshPlayingStatus]);

  useEffect(() => {
    //等待300ms，防止加载太快不好看
    setTimeout(() => {
      refresh();
    }, 300);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  let dragCounter = 0;
  const handleDragOver = useCallback((e: React.DragEvent<HTMLDivElement>) => {
    console.log("drag over");
    e.preventDefault();
  }, []);

  const handleDragEnter = (e: React.DragEvent<HTMLDivElement>) => {
    dragCounter++;
    console.log("drag enter");
    createWallpaper()
    e.preventDefault();
  };

  const handleDragLeave = (e: React.DragEvent<HTMLDivElement>) => {
    dragCounter--;
    if (dragCounter === 0) {
      // setOpenCreateWallpaperDialog(false);
      console.log("drag leave");
    }
    e.preventDefault();
  };

  const deleteWallpaper = async (wallpaper: Wallpaper) => {
    const res = await api.deleteWallpaper(wallpaper);
    if (!res.data) {
      toast.error(dictionary["local"].delete_failed);
      return;
    }
    let newWallpapers = wallpapers?.filter((item) => item.filePath !== wallpaper.filePath);
    setWallpapers(newWallpapers);
    await refreshPlayingStatus();
  }

  const handleEditWallpaper = async (wallpaper: Wallpaper) => {
    setCurrentWallpaper(wallpaper);
    setOpenCreateWallpaperDialog(true);
  }

  const settingWallpaper = async (wallpaper: Wallpaper) => {
    setCurrentWallpaper(wallpaper);
    setOpenSettingDialog(true);
  }

  const explorerWallpaper = async (wallpaper: Wallpaper) => {
    if (!wallpaper.filePath)
      return;

    const res = await api.explore(wallpaper.filePath);
    if (res.error) {
      toast.error(dictionary["local"].failed_to_open_wallpaper_folder);
      return;
    }
  }

  const createWallpaper = () => {
    setCurrentWallpaper(null);
    setOpenCreateWallpaperDialog(true);
  }

  const createPlaylist = () => {
    var wallpaper = new Wallpaper();
    wallpaper.meta.type = WallpaperType.Playlist;
    setCurrentWallpaper(wallpaper);
    setOpenCreateWallpaperDialog(true);
  }

  if (!mounted || refreshing || !wallpapers)
    return <div className="h-[calc(100vh-2.75rem)] overflow-y-auto p-5 pb-20">
      <div className="grid grid-cols-2 md:grid-cols-3 2xl:grid-cols-4 gap-4">
        {
          Array.from({ length: 12 }).map((_, i) => {
            return <div className="flex flex-col space-y-2.5" key={i}>
              <Skeleton className="aspect-[16/10] w-full rounded-[14px] bg-foreground/[0.07]" />
            </div>
          })
        }
      </div>
    </div>

  return <div
    className="relative h-full"
    onDragEnter={handleDragEnter}
    onDragLeave={handleDragLeave}
    onDragOver={handleDragOver}>
    <div className="h-[calc(100vh-2.75rem)] overflow-y-auto pb-20">
      {validWallpapers.length > 0 && filteredWallpapers.length === 0 ? (
        <div className="flex flex-col items-center justify-center py-24 text-center">
          <p className="text-base font-medium text-foreground mb-1.5">{dictionary["local"].no_wallpaper_found}</p>
          <Button
            variant="outline"
            size="sm"
            className="mt-3 rounded-full"
            onClick={() => {
              setTypeFilter("all");
              setSearchQuery("");
            }}
          >
            {dictionary["local"].clear_filter || "Clear filters"}
          </Button>
        </div>
      ) : (
      <div className="grid grid-cols-2 md:grid-cols-3 2xl:grid-cols-4 gap-4 p-5">
      {
        filteredWallpapers.map((wallpaper, index) => {
          const isPlaying = !!playingStatus?.wallpapers?.some(
            (w) => (w.filePath && w.filePath === wallpaper.filePath) || (wallpaper.meta?.id && w.meta?.id === wallpaper.meta.id)
          );
          const typeLabel = getWallpaperTypeString(dictionary, wallpaper.meta.type)
            || (wallpaper.meta.type === WallpaperType.AnimatedImg ? "GIF" : "");
          const extMatch = (wallpaper.fileName || wallpaper.filePath || "").match(/\.([a-zA-Z0-9]+)$/);
          const formatBadge = wallpaper.meta.type === WallpaperType.Playlist
            ? typeLabel
            : (extMatch ? extMatch[1].toUpperCase() : typeLabel);
          const actionBtnClass =
            "h-8 w-8 p-0 rounded-lg bg-black/60 backdrop-blur-md border border-white/15 text-white/90 hover:bg-primary hover:text-primary-foreground hover:border-primary/60 transition-all duration-150";
          const cardKey = wallpaper.filePath || wallpaper.fileUrl || String(index);
          const isPreviewing = previewKey === cardKey;
          return (
            <div
              key={cardKey}
              onMouseEnter={() => scheduleHoverPreview(cardKey)}
              onMouseLeave={cancelHoverPreview}
              className={cn(
                "relative group aspect-[16/10] w-full rounded-[14px] overflow-hidden transition-all duration-300 hover:-translate-y-0.5",
                isPlaying
                  ? "border-[2.5px] border-primary shadow-[0_0_0_4px_hsl(var(--primary)/0.18),0_16px_32px_rgba(0,0,0,0.5)]"
                  : "border border-black/10 dark:border-white/[0.12] shadow-[0_10px_24px_rgba(0,0,0,0.4)] hover:border-primary/50 hover:shadow-[0_16px_36px_-10px_rgba(0,0,0,0.55)]"
              )}
            >
              <ContextMenu modal={false}>
                <ContextMenuTrigger asChild>
                  <div
                    className="relative h-full w-full cursor-pointer overflow-hidden bg-muted/40"
                    onClick={() => {
                      showWallpaper(wallpaper, null);
                    }}
                    title={dictionary["local"].apply_to_all_screens}
                  >
                    <div className="absolute inset-0 transition-transform duration-500 ease-out group-hover:scale-[1.04]">
                      <picture className="block h-full w-full">
                        <img
                          alt={wallpaper?.meta.title}
                          className="absolute inset-0 h-full w-full object-cover"
                          height="200"
                          src={wallpaper?.coverUrl || wallpaper?.fileUrl || "/wp-placeholder.webp"}
                          width="320"
                        />
                      </picture>
                      <HoverPreview wallpaper={wallpaper} active={isPreviewing} />
                    </div>

                    {/* 左上角状态/格式毛玻璃胶囊 */}
                    <div className="pointer-events-none absolute top-2.5 start-2.5 z-10 flex items-center gap-1.5">
                      {isPlaying ? (
                        <span className="inline-flex items-center gap-1.5 rounded-full bg-primary/95 px-2.5 py-1 text-[12px] font-bold leading-none text-primary-foreground shadow-md backdrop-blur-md border border-primary/40">
                          <span className="h-1.5 w-1.5 rounded-full bg-primary-foreground animate-pulse" />
                          <span>{formatBadge || "LIVE"}</span>
                        </span>
                      ) : formatBadge ? (
                        <span className="inline-flex items-center rounded-full bg-black/60 px-2.5 py-1 text-[12px] font-bold leading-none tracking-wide text-slate-50 backdrop-blur-md border border-white/20">
                          <span>{formatBadge}</span>
                        </span>
                      ) : null}
                    </div>

                    {/* 顶部悬停多屏快速应用 */}
                    {playingStatus?.screens && playingStatus?.screens?.length > 1 && (
                      <div className="absolute top-2.5 end-2.5 z-20 flex flex-wrap justify-end gap-1 opacity-0 transition-opacity duration-200 group-hover:opacity-100">
                        {[...playingStatus.screens].map((screen, sIdx) => (
                          <Button
                            key={sIdx}
                            onClick={(e) => {
                              showWallpaper(wallpaper, screen);
                              e.stopPropagation();
                            }}
                            className={actionBtnClass}
                            title={dictionary["local"].apply_screen_effect.replace('{0}', `${screen.deviceName}`)}
                            variant="ghost"
                          >
                            <span className="text-[11px] font-bold">{sIdx + 1}</span>
                          </Button>
                        ))}
                      </div>
                    )}

                    {/* 底部渐变遮罩：左标题 + 右类型标签（悬停平滑切换为玻璃操作条） */}
                    <div className="absolute inset-x-0 bottom-0 z-10 bg-gradient-to-t from-black/85 via-black/40 to-transparent pt-7 pb-2.5 px-3 transition-all duration-200">
                      <div className="flex items-center justify-between gap-2">
                        <div
                          className="min-w-0 flex-1 truncate text-[15px] font-semibold text-white drop-shadow-sm transition-all duration-200 group-hover:pe-[140px]"
                          title={wallpaper?.meta?.title}
                        >
                          {wallpaper?.meta?.title}
                        </div>
                        {typeLabel && (
                          <span className="shrink-0 text-[12px] font-medium text-white/75 transition-opacity duration-150 group-hover:opacity-0">
                            {typeLabel}
                          </span>
                        )}
                      </div>
                      <div className="pointer-events-none absolute end-2.5 bottom-2 z-20 flex shrink-0 items-center gap-1 opacity-0 translate-y-1 transition-all duration-200 group-hover:pointer-events-auto group-hover:opacity-100 group-hover:translate-y-0">
                          <Button
                            className={actionBtnClass}
                            title={dictionary["local"].setting}
                            variant="ghost"
                            onClick={(e) => { settingWallpaper(wallpaper); e.stopPropagation(); }}
                          >
                            <svg
                              className="h-4 w-4"
                              fill="none"
                              stroke="currentColor"
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              strokeWidth="2"
                              viewBox="0 0 24 24"
                              xmlns="http://www.w3.org/2000/svg"
                            >
                              <path d="M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z" />
                              <circle cx="12" cy="12" r="3" />
                            </svg>
                          </Button>
                          <Button
                            onClick={(e) => { handleEditWallpaper(wallpaper); e.stopPropagation(); }}
                            className={actionBtnClass}
                            title={dictionary["local"].edit}
                            variant="ghost"
                          >
                            <svg
                              className="h-4 w-4"
                              fill="none"
                              height="24"
                              stroke="currentColor"
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              strokeWidth="2"
                              viewBox="0 0 24 24"
                              width="24"
                              xmlns="http://www.w3.org/2000/svg"
                            >
                              <path d="M17 3a2.85 2.83 0 1 1 4 4L7.5 20.5 2 22l1.5-5.5Z" />
                              <path d="m15 5 4 4" />
                            </svg>
                          </Button>
                          <Button
                            onClick={(e) => { explorerWallpaper(wallpaper); e.stopPropagation(); }}
                            className={actionBtnClass}
                            title={dictionary["local"].open_folder}
                            variant="ghost"
                          >
                            <svg
                              className="h-4 w-4"
                              fill="none"
                              height="24"
                              stroke="currentColor"
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              strokeWidth="2"
                              viewBox="0 0 24 24"
                              width="24"
                              xmlns="http://www.w3.org/2000/svg"
                            >
                              <path d="m6 14 1.45-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.55 6a2 2 0 0 1-1.94 1.5H4a2 2 0 0 1-2-2V5c0-1.1.9-2 2-2h3.93a2 2 0 0 1 1.66.9l.82 1.2a2 2 0 0 0 1.66.9H18a2 2 0 0 1 2 2v2" />
                            </svg>
                          </Button>
                          <AlertDialog onOpenChange={setIsAlertDialogOpen}>
                            <AlertDialogTrigger asChild>
                              <Button
                                onClick={(e) => e.stopPropagation()}
                                className="h-8 w-8 p-0 rounded-lg bg-black/55 backdrop-blur-md border border-white/15 text-white/90 hover:bg-red-500/90 hover:text-white hover:border-red-300/60 transition-all duration-150"
                                title={dictionary["local"].delete}
                                variant="ghost"
                              >
                                <svg
                                  className="h-4 w-4"
                                  fill="none"
                                  stroke="currentColor"
                                  strokeLinecap="round"
                                  strokeLinejoin="round"
                                  strokeWidth="2"
                                  viewBox="0 0 24 24"
                                  xmlns="http://www.w3.org/2000/svg"
                                >
                                  <path d="M3 6h18" />
                                  <path d="M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6" />
                                  <path d="M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2" />
                                </svg>
                              </Button>
                            </AlertDialogTrigger>
                            <AlertDialogContent>
                              <AlertDialogHeader>
                                <AlertDialogTitle>{dictionary["local"].delete_confirm}</AlertDialogTitle>
                                <AlertDialogDescription>
                                  {dictionary["local"].confirm_delete}
                                </AlertDialogDescription>
                              </AlertDialogHeader>
                              <AlertDialogFooter>
                                <AlertDialogCancel onClick={(e) => {
                                  e.stopPropagation();
                                }}>
                                  {dictionary["local"].cancel}
                                </AlertDialogCancel>
                                <AlertDialogAction onClick={(e) => {
                                  deleteWallpaper(wallpaper);
                                  e.stopPropagation();
                                }}>
                                  {dictionary["local"].delete}
                                </AlertDialogAction>
                              </AlertDialogFooter>
                            </AlertDialogContent>
                          </AlertDialog>
                        </div>
                      </div>
                    </div>
                  </ContextMenuTrigger>
                <ContextMenuContent>
                  <ContextMenuItem onClick={(e) => {
                    createWallpaper()
                    e.stopPropagation();
                  }}>
                    {dictionary["local"].create_wallpaper}
                  </ContextMenuItem>
                  <ContextMenuItem onClick={(e) => {
                    createPlaylist()
                    e.stopPropagation();
                  }}>
                    {dictionary["local"].create_playlist}
                  </ContextMenuItem>
                </ContextMenuContent>
              </ContextMenu>
            </div>
          )
        })
      }
      {/* 创建按钮 */}
      <div className={cn([
        "relative group aspect-[16/10] w-full rounded-[14px] overflow-hidden border-2 border-dashed border-slate-300/90 dark:border-white/15 bg-card/45 backdrop-blur-md transition-all duration-300 hover:border-primary/50 hover:bg-primary/[0.05] hover:-translate-y-0.5",
        {
          "hidden": !mounted || !wallpapers || wallpapers.length === 0 || isFiltering,
        }])}>
        <div className="h-full w-full">
          <CreateWallpaperButton
            createWallpaper={createWallpaper} createList={createPlaylist} />
        </div>
      </div>
      </div>
      )}
      {
        wallpapers &&
        wallpapers.length > 0 &&
        playingStatus?.wallpapers &&
        playingStatus?.wallpapers.length > 0 &&
        <ToolBar />
      }
    </div>
    {
      mounted && !refreshing && (!wallpapers || wallpapers.length === 0) &&
      <div className="flex items-center justify-center h-[calc(100vh-2.75rem)] -mt-[calc(100vh-2.75rem)]">
        <div className="flex flex-col items-center justify-center rounded-2xl border border-border/70 bg-card/70 px-10 py-9 backdrop-blur-xl shadow-xl">
          <h2 className="text-xl font-semibold mb-2">{dictionary["local"].no_wallpaper_found}</h2>
          <p className="text-sm text-muted-foreground mb-5">{dictionary["local"].you_can_create_wallpaper}</p>
          <div className="flex gap-3">
            <Button onClick={() => createWallpaper()} >
              {dictionary["local"].create_wallpaper}
            </Button>
            <Button variant="outline" asChild>
              <Link href={`/${lang}/settings/wallpaper`}>
                {dictionary["local"].modify_folder}
              </Link>
            </Button>
          </div>
        </div>
      </div>
    }

    <WallpaperDialog
      open={openCreateWallpaperDialog}
      wallpaper={currentWallpaper}
      onChange={(e) => setOpenCreateWallpaperDialog(e)}
      createSuccess={() => {
        setOpenCreateWallpaperDialog(false)
        refresh();
      }}
      updateSuccess={(e) => {
        setOpenCreateWallpaperDialog(false)
        //只更新修改的wallpaper
        let newWallpapers = wallpapers?.map((item) => {
          if (item.filePath === e.filePath) {
            //修改cover缓存
            e.coverUrl = e.coverUrl + `?t=${Date.now()}`;
            return e;
          }
          return item;
        });
        setWallpapers(newWallpapers);
      }}
    />
    {
      currentWallpaper && <SettingDialog
        open={openSettingDialog}
        wallpaper={currentWallpaper}
        onChange={(e) => setOpenSettingDialog(e)}
        saveSuccess={(e) => {
          setOpenSettingDialog(false)
          //只更新修改的wallpaper
          let newWallpapers = wallpapers?.map((item) => {
            if (item.filePath === e.filePath) {
              return e;
            }
            return item;
          });
          setWallpapers(newWallpapers);
        }} />
    }
  </div >
};

export default LocalPage;
