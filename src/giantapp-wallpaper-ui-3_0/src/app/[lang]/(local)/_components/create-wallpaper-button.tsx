import { Button } from '@/components/ui/button';
import React from 'react';
import { WallpaperIcon, ListPlus } from "lucide-react"
import { getGlobal } from '@/i18n-config';
import { langDictAtom } from '@/atoms/lang';
import { useAtomValue } from 'jotai';

interface Props {
    //创建壁纸回调
    createWallpaper: () => void;
    //创建列表回调
    createList: () => void;
}

function CreateWallpaperButton({ createWallpaper, createList }: Props) {
  const dictionary = useAtomValue(langDictAtom);
    return (
        <div className="flex w-full h-full justify-center items-center p-3">
            <div className="flex justify-center items-center gap-3">
                <Button
                    title={dictionary['local'].create_wallpaper}
                    variant="ghost"
                    className="flex h-auto flex-col items-center gap-1.5 rounded-xl px-4 py-3 text-muted-foreground hover:bg-primary/10 hover:text-primary transition-all duration-200"
                    onClick={() => createWallpaper()}
                >
                    <WallpaperIcon className="h-5 w-5" />
                    <span className="text-xs font-medium">{dictionary['local'].create_wallpaper}</span>
                </Button>
                <div className="h-8 w-px bg-border/70" />
                <Button
                    title={dictionary['local'].create_playlist}
                    variant="ghost"
                    className="flex h-auto flex-col items-center gap-1.5 rounded-xl px-4 py-3 text-muted-foreground hover:bg-primary/10 hover:text-primary transition-all duration-200"
                    onClick={() => createList()}
                >
                    <ListPlus className="h-5 w-5" />
                    <span className="text-xs font-medium">{dictionary['local'].create_playlist}</span>
                </Button>
            </div>
        </div>
    );
}

export default CreateWallpaperButton;