import { Wallpaper, WallpaperType } from "@/lib/client/types/wallpaper"
import { useCallback, useEffect } from "react";
import { Reply } from "lucide-react"
import { cn } from "@/lib/utils";
import { Button } from "@/components/ui/button";
import PlaybackProgress from "./playback-progress";
import PlaylistSheet from "./playlist-sheet";
import api from "@/lib/client/api";
import AudioIndexBtn from "./audio-index-btn";
import AudioVolumeBtn from "./audio-volume-btn";
import { useAtom, useAtomValue, useSetAtom } from "jotai";
import { canPauseAtom, getScreenIndex, isPausedAtom, isPlaylistAtom, playingStatusAtom, playingWallpapersAtom, selectedWallpaperAtom } from "@/atoms/player";
import { langDictAtom } from "@/atoms/lang";
import { toast } from "sonner";

interface ToolBarProps extends React.HTMLAttributes<HTMLElement> {
    // playingStatus: PlayingStatus
    // onChangePlayingStatus: (e?: PlayingStatus) => void
}
export function ToolBar({ /*playingStatus, onChangePlayingStatus*/ }: ToolBarProps) {
    const dictionary = useAtomValue(langDictAtom);
    const canPause = useAtomValue(canPauseAtom);
    const [playingWallpapers, setPlayingWallpapers] = useAtom(playingWallpapersAtom);
    const singlePlaylistMode = playingWallpapers.length == 1;
    const [selectedWallpaper, setSelectedWallpaper] = useAtom(selectedWallpaperAtom);
    const showPlaylistButton = useAtomValue(isPlaylistAtom);
    const isPaused = useAtomValue(isPausedAtom);
    const setPlayingStatus = useSetAtom(playingStatusAtom);

    const refreshPlayingStatus = useCallback(async () => {
        const _playingStatus = await api.getPlayingStatus();
        if (_playingStatus.error) {
            toast.error(dictionary["local"].failed_to_get_current_wallpaper)
            console.log(_playingStatus.error)
            return;
        }
        setPlayingStatus(_playingStatus.data);
    }, [dictionary, setPlayingStatus]);

    //监控wallpapers，如果只有一个，默认选中
    useEffect(() => {
        if (playingWallpapers.length == 1)
            setSelectedWallpaper(playingWallpapers[0]);
        else {
            //如果被选中的的屏幕还有数据，就选中
            const currentScreenIndex = getScreenIndex(selectedWallpaper);
            var exist = playingWallpapers.find(x => getScreenIndex(x) === currentScreenIndex);
            if (selectedWallpaper && !exist)
                setSelectedWallpaper(null);
            if (exist)
                setSelectedWallpaper(exist);
        }
    }, [playingWallpapers, selectedWallpaper, setSelectedWallpaper]);

    const handleStopClick = useCallback(() => {
        //获取要关闭的屏幕
        api.stopWallpaper(getScreenIndex(selectedWallpaper));

        //更新playlist
        if (selectedWallpaper) {
            var index = playingWallpapers.indexOf(selectedWallpaper);
            if (index > -1) {
                var newWallpapers = [...playingWallpapers];
                newWallpapers.splice(index, 1);
                setPlayingWallpapers(newWallpapers);
            }
        }
        else {
            setPlayingWallpapers([]);
        }
    }, [playingWallpapers, selectedWallpaper, setPlayingWallpapers]);

    const handlePlayClick = useCallback(async () => {
        const screeIndex = getScreenIndex(selectedWallpaper);
        api.resumeWallpaper(screeIndex);
        // const wallpapers = playingWallpapers.map(x => {
        //     // var playingWallpaper = Wallpaper.findPlayingWallpaper(x);
        //     var playingWallpaper = x;
        //     if (screeIndex < 0 || playingWallpaper.runningInfo.screenIndexes[0] === screeIndex) {
        //         playingWallpaper.runningInfo.isPaused = false;
        //     }
        //     return x;
        // });
        // setPlayingWallpapers(wallpapers);
        await refreshPlayingStatus();
    }, [refreshPlayingStatus, selectedWallpaper]);

    const handlePauseClick = useCallback(async () => {
        const screeIndex = getScreenIndex(selectedWallpaper);
        await api.pauseWallpaper(screeIndex);
        // const wallpapers = playingWallpapers.map(x => {
        //     // var playingWallpaper = Wallpaper.findPlayingWallpaper(x);
        //     var playingWallpaper = x;
        //     if (screeIndex < 0 || playingWallpaper.runningInfo.screenIndexes[0] === screeIndex) {
        //         playingWallpaper.runningInfo.isPaused = true;
        //     }
        //     return x;
        // })
        // setPlayingWallpapers(wallpapers);
        refreshPlayingStatus();
    }, [refreshPlayingStatus, selectedWallpaper]);

    //播放列表中的下一个壁纸
    const playNextWallpaper = useCallback(async () => {
        if (selectedWallpaper)
            await api.playNextInPlaylist(selectedWallpaper);
        await refreshPlayingStatus();
    }, [refreshPlayingStatus, selectedWallpaper]);

    const playPreviousWallpaper = useCallback(async () => {
        if (selectedWallpaper)
            await api.playPrevInPlaylist(selectedWallpaper);
        await refreshPlayingStatus();
    }, [refreshPlayingStatus, selectedWallpaper]);

    const showProgress = Boolean(
        (selectedWallpaper && (selectedWallpaper?.meta.type == WallpaperType.Video || selectedWallpaper?.meta.type == WallpaperType.Playlist)) ||
        (singlePlaylistMode && playingWallpapers[0] && (playingWallpapers[0].meta.type == WallpaperType.Video || playingWallpapers[0].meta.type == WallpaperType.Playlist))
    );

    const isMultiOverview = !selectedWallpaper && playingWallpapers.length > 1;

    return <div className="fixed bottom-0 start-[72px] end-0 z-40 h-[62px] border-t border-border/80 dark:border-white/10 bg-background/95 dark:bg-[#09090b] flex items-center px-[22px] gap-5">
        {/* 左侧：单屏显示当前播放信息，多屏未选中时以卡片胶囊并排展示各屏壁纸（点击可切入单屏控制） */}
        <div className={cn(
            "flex items-center min-w-0 overflow-hidden h-full",
            isMultiOverview ? "flex-1 gap-2.5 overflow-x-auto" : "w-[260px] shrink-0"
        )}>
            {playingWallpapers.map((item, index) => {
                const isSelected = selectedWallpaper == item;
                const showBackBtn = isSelected && playingWallpapers.length > 1;
                const showWallpaperItem = isSelected || !selectedWallpaper;//只显示选中的，如果没选中就都显示
                const screenNum = getScreenIndex(item);
                const screenBadge = screenNum >= 0 ? screenNum + 1 : index + 1;

                if (!showWallpaperItem) return null;

                if (isMultiOverview) {
                    return (
                        <button
                            key={index}
                            type="button"
                            onClick={() => setSelectedWallpaper(item)}
                            title={item.meta.title}
                            className="group flex w-[220px] items-center gap-2.5 rounded-[10px] border border-border/70 dark:border-white/10 bg-foreground/[0.04] dark:bg-white/[0.04] hover:border-primary/45 hover:bg-primary/10 px-2.5 py-1.5 transition-all shrink-0 text-start"
                        >
                            <div className="relative shrink-0">
                                <img
                                    alt="Cover"
                                    className="h-[34px] w-[52px] rounded-[7px] object-cover border border-black/10 dark:border-white/20"
                                    height={34}
                                    src={item.coverUrl || "/wp-placeholder.webp"}
                                    width={52}
                                />
                                <span className="absolute -top-1 -start-1 flex h-4 min-w-[16px] items-center justify-center rounded-full bg-primary px-1 text-[10px] font-bold text-primary-foreground shadow-sm ring-2 ring-background dark:ring-[#09090b]">
                                    {screenBadge}
                                </span>
                            </div>
                            <div className="flex flex-col min-w-0 pe-1">
                                <span className="truncate text-[13px] font-semibold text-foreground group-hover:text-primary transition-colors">
                                    {item.meta.title}
                                </span>
                                {item.meta.description && (
                                    <span className="truncate text-[11px] text-muted-foreground">
                                        {item.meta.description}
                                    </span>
                                )}
                            </div>
                        </button>
                    );
                }

                return <div key={index} className="flex items-center min-w-0 gap-3" >
                    {
                        showBackBtn && <button className="p-1.5 rounded-lg text-slate-400 hover:text-foreground hover:bg-foreground/10 transition-colors shrink-0" onClick={() => setSelectedWallpaper(null)} title={dictionary['local'].return_to_list}>
                            <Reply className="h-4 w-4" />
                            <span className="sr-only">{dictionary['local'].return_to_list}</span>
                        </button>
                    }
                    <picture onClick={() => isSelected ? setSelectedWallpaper(null) : setSelectedWallpaper(singlePlaylistMode ? null : item)} className={cn(["relative shrink-0", { "cursor-pointer": !singlePlaylistMode }])}>
                        <img
                            alt="Cover"
                            title={item.meta.title}
                            className={cn([
                                "h-[34px] w-[52px] rounded-[7px] object-cover border border-black/10 dark:border-white/20 transition-all",
                                { "hover:border-primary": !singlePlaylistMode }
                            ])}
                            height={34}
                            src={item.coverUrl || "/wp-placeholder.webp"}
                            width={52}
                        />
                        {playingWallpapers.length > 1 && (
                            <span className="absolute -top-1.5 -start-1.5 flex h-4 min-w-[16px] items-center justify-center rounded-full bg-primary px-1 text-[10px] font-bold text-primary-foreground shadow-sm ring-2 ring-background dark:ring-[#09090b]">
                                {screenBadge}
                            </span>
                        )}
                    </picture>
                    {
                        isSelected && <div className="flex flex-col min-w-0">
                            <div className="truncate text-[15px] font-semibold text-foreground dark:text-slate-50 leading-tight">{item.meta.title}</div>
                            {item.meta.description && <div className="truncate text-[13px] text-muted-foreground leading-tight mt-0.5">{item.meta.description}</div>}
                        </div>
                    }
                </div>
            })}
        </div>

        {/* 中间：单行长渐变进度条（多屏总览态不占位，把空间让给多屏胶囊） */}
        {!isMultiOverview && (
            <div className="flex flex-1 min-w-0 items-center">
                {showProgress && <PlaybackProgress screenIndex={getScreenIndex(selectedWallpaper)} />}
            </div>
        )}

        {/* 右侧：控制按钮 + 音量集中排列 */}
        <div className="flex items-center gap-2 shrink-0">
            <Button variant="ghost" size="icon" className="h-8 w-8 rounded-full text-foreground/80 dark:text-slate-200 hover:text-foreground hover:bg-foreground/10 transition-colors" title={dictionary['local'].stop} onClick={handleStopClick}>
                <svg
                    className="h-3.5 w-3.5"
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
                    <rect height="16" rx="2.5" ry="2.5" width="16" x="4" y="4" />
                </svg>
            </Button>
            {
                showPlaylistButton && <Button onClick={playPreviousWallpaper} variant="ghost" size="icon" className="h-8 w-8 rounded-full text-foreground/80 dark:text-slate-200 hover:text-foreground hover:bg-foreground/10" title={dictionary['local'].previous_wallpaper}>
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
                        <polygon points="11 19 2 12 11 5 11 19" />
                        <polygon points="22 19 13 12 22 5 22 19" />
                    </svg>
                </Button>
            }
            {
                canPause && isPaused && <Button variant="ghost" size="icon" className="h-[34px] w-[34px] rounded-full bg-primary text-primary-foreground hover:bg-primary/90 hover:text-primary-foreground transition-colors" title={dictionary['local'].play} onClick={handlePlayClick}>
                    <svg
                        className="h-4 w-4 ms-0.5"
                        fill="currentColor"
                        height="24"
                        viewBox="0 0 24 24"
                        width="24"
                        xmlns="http://www.w3.org/2000/svg"
                    >
                        <polygon points="6 4 20 12 6 20 6 4" />
                    </svg>
                </Button>
            }
            {
                canPause && !isPaused && <Button variant="ghost" size="icon" className="h-[34px] w-[34px] rounded-full bg-primary text-primary-foreground hover:bg-primary/90 hover:text-primary-foreground transition-colors" title={dictionary['local'].pause} onClick={handlePauseClick}>
                    <svg
                        className="h-4 w-4"
                        fill="currentColor"
                        height="24"
                        viewBox="0 0 24 24"
                        width="24"
                        xmlns="http://www.w3.org/2000/svg"
                    >
                        <rect height="15" rx="1.5" ry="1.5" width="4" x="6.5" y="4.5" />
                        <rect height="15" rx="1.5" ry="1.5" width="4" x="13.5" y="4.5" />
                    </svg>
                </Button>
            }
            {
                showPlaylistButton && <Button onClick={playNextWallpaper} variant="ghost" size="icon" className="h-8 w-8 rounded-full text-foreground/80 dark:text-slate-200 hover:text-foreground hover:bg-foreground/10" title={dictionary['local'].next_wallpaper}>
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
                        <polygon points="13 19 22 12 13 5 13 19" />
                        <polygon points="2 19 11 12 2 5 2 19" />
                    </svg>
                </Button>
            }
            <div className="ms-1 flex items-center">
                {getScreenIndex(selectedWallpaper) >= 0 ?
                    <>
                        {canPause && <AudioVolumeBtn />}
                    </>
                    :
                    <AudioIndexBtn />
                }
            </div>
        </div>
    </div>
}
