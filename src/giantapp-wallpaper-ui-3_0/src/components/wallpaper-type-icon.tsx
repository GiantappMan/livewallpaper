import { WallpaperType } from "@/lib/client/types/wallpaper";
import { FileImageIcon, FileVideoIcon, ListVideoIcon, SparklesIcon } from "lucide-react"
export const WallpaperTypeIcon = ({ type, className = "w-3.5 h-3.5 shrink-0 opacity-85 bg-transparent" }: { type?: WallpaperType; className?: string }) => {
    switch (type) {
        case WallpaperType.Img:
            return <FileImageIcon className={className} />;
        case WallpaperType.AnimatedImg:
            return <SparklesIcon className={className} />;
        case WallpaperType.Video:
            return <FileVideoIcon className={className} />;
        case WallpaperType.Playlist:
            return <ListVideoIcon className={className} />;
        default:
            return null;
    }
};
