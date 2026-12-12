import { useLayoutEffect, useRef, type ReactNode } from 'react';
import { SegmentedControl, SegmentedControlItem } from '@ui-sdk/react/segmented-control';
import { GlassLens } from '@/components/liquid-glass/glass-lens';
import { useChromeGlass } from './useChromeGlass';
import { send } from './bridge';
import './sol-tabs.css';

type Item = { value: string; label: ReactNode; ariaLabel?: string; icon?: ReactNode };
type Props = {
  value: string;
  change: (value: string) => void;
  items: Item[];
  label: string;
  className?: string;
};

export default function SolTabs({value, change, items, label, className = ''}: Props) {
  // Keep the same controls mounted and focused while the GPU prepares the lens.
  const ready = useChromeGlass();
  const root = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const track = root.current?.querySelector<HTMLElement>('.sol-glass-track');
    if (!track || ready) return;
    const buttons = Array.from(track.querySelectorAll<HTMLElement>('[role=radio]'));
    const selected = buttons.find(el => el.getAttribute('aria-checked') === 'true');
    if (!selected) return;
    const place = (el: HTMLElement) => {
      track.style.setProperty('--tab-x', el.offsetLeft + 'px');
      track.style.setProperty('--tab-width', el.offsetWidth + 'px');
    };
    const align = () => place(selected);
    align();
    const observer = new ResizeObserver(align);
    buttons.forEach(button => observer.observe(button));
    observer.observe(track);
    let pointer = -1, start = 0, dragging = false;
    const down = (e: PointerEvent) => {
      if (!e.isPrimary || e.button !== 0) return;
      pointer = e.pointerId;
      start = e.clientX;
    };
    const nearest = (x: number) => {
      const distance = (el: HTMLElement) => {
        const rect = el.getBoundingClientRect();
        return Math.max(rect.left - x, x - rect.right, 0);
      };
      return buttons.reduce((a,b) => distance(a) <= distance(b) ? a : b);
    };
    const move = (e: PointerEvent) => {
      if (pointer !== e.pointerId || (!dragging && Math.abs(e.clientX - start) < 4)) return;
      if (!dragging) track.setPointerCapture(pointer);
      dragging = true;
      place(nearest(e.clientX));
    };
    const end = (e: PointerEvent) => {
      if (pointer !== e.pointerId) return;
      pointer = -1;
      if (!dragging) return;
      dragging = false;
      const target = e.type === 'pointerup' ? nearest(e.clientX) : selected;
      place(target);
      if (target !== selected) {
        target.focus({preventScroll:true});
        target.click();
      }
    };
    track.addEventListener('pointerdown', down);
    track.addEventListener('pointermove', move);
    track.addEventListener('pointerup', end);
    track.addEventListener('pointercancel', end);
    track.addEventListener('lostpointercapture', end);
    return () => {
      observer.disconnect();
      track.removeEventListener('pointerdown', down);
      track.removeEventListener('pointermove', move);
      track.removeEventListener('pointerup', end);
      track.removeEventListener('pointercancel', end);
      track.removeEventListener('lostpointercapture', end);
    };
  }, [ready, value, items.length]);
  return (
    <div ref={root} className={`sol-tabs sol-glass-tabs ${ready ? '' : 'sol-native-tabs'} ${className}`}>
      <SegmentedControl<string> aria-label={label} value={value} orientation="horizontal"
        onValueChange={next => { if (next !== null) change(next); }}
        data-glass-host="" className="sol-glass-track relative isolate items-center rounded-full">
        {ready && <GlassLens value={value} orientation="horizontal" />}
        {items.map(item => (
          <SegmentedControlItem key={item.value} value={item.value} aria-label={item.ariaLabel}
            className="relative inline-flex items-center justify-center rounded-full whitespace-nowrap select-none">
            {ready && item.value === value && <span aria-hidden data-glass-highlight=""
              className="absolute inset-0 rounded-full [[data-glass-moving]_&]:opacity-0" />}
            {item.icon && <span className="relative z-20 flex">{item.icon}</span>}
            <span className="relative z-20">{item.label}</span>
          </SegmentedControlItem>
        ))}
      </SegmentedControl>
    </div>
  );
}

type SettingProps = {
  id: 'language' | 'theme' | 'spelling' | 'spellingOnline';
  label: string;
  index: number;
  options: string[];
  hints?: (string | undefined)[];
};

export function SettingTabs({id, label, index, options, hints}: SettingProps) {
  return <SolTabs label={label} value={String(index)} className="settings-choice"
    change={value => send({type: 'settings.set', id, index: Number(value)})}
    items={options.map((text, i) => ({
      value: String(i), label: hints?.[i] ? <span title={hints[i]}>{text}</span> : text,
    }))} />;
}
