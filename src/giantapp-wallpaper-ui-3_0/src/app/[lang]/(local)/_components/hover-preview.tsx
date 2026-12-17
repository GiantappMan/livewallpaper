"use client";

import { useEffect, useMemo, useRef, useState } from "react";
import { Wallpaper, WallpaperType } from "@/lib/client/types/wallpaper";
import { cn } from "@/lib/utils";

interface HoverPreviewProps {
  wallpaper: Wallpaper;
  active: boolean;
}

function resolvePreviewTarget(wallpaper: Wallpaper): { kind: "video" | "animated_img"; url: string } | null {
  const type = wallpaper.meta?.type;
  if (type === WallpaperType.Video && wallpaper.fileUrl) {
    return { kind: "video", url: wallpaper.fileUrl };
  }
  if (type === WallpaperType.AnimatedImg && wallpaper.fileUrl) {
    return { kind: "animated_img", url: wallpaper.fileUrl };
  }
  if (type === WallpaperType.Playlist) {
    const first = wallpaper.meta?.wallpapers?.find(
      (w) => w?.fileUrl && (w.meta?.type === WallpaperType.Video || w.meta?.type === WallpaperType.AnimatedImg)
    );
    if (first?.fileUrl) {
      return {
        kind: first.meta.type === WallpaperType.Video ? "video" : "animated_img",
        url: first.fileUrl,
      };
    }
  }
  return null;
}

export function HoverPreview({ wallpaper, active }: HoverPreviewProps) {
  const target = useMemo(() => resolvePreviewTarget(wallpaper), [wallpaper]);
  const [ready, setReady] = useState(false);
  const [failed, setFailed] = useState(false);
  const videoRef = useRef<HTMLVideoElement>(null);

  // 退出预览或切换壁纸源时重置状态并立即释放解码器缓冲
  useEffect(() => {
    setReady(false);
    setFailed(false);
    const el = videoRef.current;
    return () => {
      if (el) {
        el.pause();
        el.removeAttribute("src");
        el.load();
      }
    };
  }, [active, target?.url]);

  if (!active || !target || failed) return null;

  if (target.kind === "video") {
    return (
      <video
        ref={videoRef}
        src={target.url}
        muted
        autoPlay
        loop
        playsInline
        preload="auto"
        onPlaying={() => setReady(true)}
        onError={() => setFailed(true)}
        className={cn(
          "pointer-events-none absolute inset-0 h-full w-full object-cover transition-opacity duration-300",
          ready ? "opacity-100" : "opacity-0"
        )}
      />
    );
  }

  return (
    <img
      src={target.url}
      alt=""
      onLoad={() => setReady(true)}
      onError={() => setFailed(true)}
      className={cn(
        "pointer-events-none absolute inset-0 h-full w-full object-cover transition-opacity duration-300",
        ready ? "opacity-100" : "opacity-0"
      )}
    />
  );
}
