import { cn } from "@/lib/utils";
import Link from "next/link";

interface Props {
  name?: string;
  href: string;
  icon?: any;
  selectedIcon?: any;
  current?: boolean;
  badge?: number;
}

export default function NavMenuItem(props: Props) {
  const Icon = props.icon;
  const SelectedIcon = props.selectedIcon || props.icon;

  return (
    <Link
      prefetch={false}
      title={props.name}
      href={props.href}
      className={cn(
        "relative group flex h-11 w-11 items-center justify-center rounded-[12px] transition-all duration-200 border",
        props.current
          ? "bg-primary/15 text-primary border-primary/30"
          : "border-transparent text-muted-foreground hover:bg-foreground/[0.06] hover:text-foreground"
      )}
      aria-label={props.name}
      aria-current={props.current ? "page" : undefined}
    >
      {props.current ? (
        <SelectedIcon className="h-5 w-5 transition-transform duration-200 scale-105" aria-hidden="true" />
      ) : (
        <Icon className="h-5 w-5 transition-transform duration-200 group-hover:scale-105" aria-hidden="true" />
      )}
      {props.badge ? (
        <span
          className="absolute -top-1 -end-1 min-w-[16px] h-4 px-1 rounded-full bg-primary text-primary-foreground text-[10px] font-semibold leading-4 text-center tabular-nums shadow-sm"
          title={props.badge > 99 ? "99+" : String(props.badge)}
        >
          {props.badge > 99 ? "99+" : props.badge}
        </span>
      ) : null}
    </Link>
  );
}
