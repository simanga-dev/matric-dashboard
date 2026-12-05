<script lang="ts">
	import { Button } from '$lib/components/ui/button';
	import * as Table from '$lib/components/ui/table';
	import { cn } from '$lib/utils';
	import {
		dumbbellChange,
		dumbbellDomain,
		formatSignedChange,
		sortDumbbellRows,
		truncateLabel,
		type DumbbellRow,
		type DumbbellSort
	} from './dumbbell-chart';

	/**
	 * Dumbbell chart comparing two values per row on a shared 0-100 scale, e.g.
	 * a subject's pass percentage in two years. Each row shows the earlier
	 * value `a` and later value `b` joined by a track, with a change column,
	 * sort control, hover and focus tooltips and an accessible table view.
	 * Without an earlier series (or any `a` values) it shows single dots only.
	 */
	interface Props {
		rows: DumbbellRow[];
		/** Accessible name for the chart, e.g. "Subject pass percentage, 2023 vs 2024". */
		label: string;
		/** Legend label for the earlier value `a`. Omit when there is nothing to compare. */
		seriesA?: string;
		/** Legend label for the later value `b`. */
		seriesB: string;
		/** Heading of the label column in the table view. */
		labelHeading?: string;
		/** Fixed value domain. Defaults to the rows' range padded and snapped to tens within 0-100. */
		domain?: [number, number];
		/** Formats values in tooltips, the table and accessible labels. Dot labels show one decimal. */
		valueFormat?: (value: number) => string;
	}

	let {
		rows,
		label,
		seriesA,
		seriesB,
		labelHeading = 'Name',
		domain,
		valueFormat = (value: number) => `${value.toFixed(1)}%`
	}: Props = $props();

	const id = $props.id();
	const rowHeight = 34;
	const axisHeight = 24;
	const bottomPadding = 6;

	let width = $state(0);
	let sort = $state<DumbbellSort>('latest');
	let showTable = $state(false);
	let hovered = $state<string | null>(null);
	let focused = $state<string | null>(null);

	let compare = $derived(seriesA !== undefined && rows.some((row) => row.a !== null));
	let ordered = $derived(sortDumbbellRows(rows, compare ? sort : 'latest'));
	let range = $derived(domain ?? dumbbellDomain(rows));

	let svgWidth = $derived(Math.max(width, 280));
	let compact = $derived(svgWidth < 440);
	let labelWidth = $derived(compact ? 92 : svgWidth < 640 ? 140 : 180);
	let changeWidth = $derived(compare ? (compact ? 54 : 68) : 0);
	let valueGutter = $derived(compact ? 32 : 38);
	let plotStart = $derived(labelWidth + 12 + valueGutter);
	let plotEnd = $derived(svgWidth - changeWidth - 8 - valueGutter);
	let svgHeight = $derived(axisHeight + ordered.length * rowHeight + bottomPadding);
	// Roughly 6.6px per character at the 12px label size.
	let maxLabelChars = $derived(Math.max(6, Math.floor((labelWidth - 4) / 6.6)));

	let ticks = $derived.by(() => {
		const [min, max] = range;
		const step = (plotEnd - plotStart) / ((max - min) / 10) < 34 ? 20 : 10;
		const values: number[] = [];
		for (let value = Math.ceil(min / step) * step; value <= max; value += step) values.push(value);
		return values;
	});

	let activeKey = $derived(hovered ?? focused);
	let activeIndex = $derived(ordered.findIndex((row) => row.key === activeKey));
	let active = $derived(ordered[activeIndex] ?? null);

	function xScale(value: number) {
		const [min, max] = range;
		const clamped = Math.min(max, Math.max(min, value));
		return plotStart + ((clamped - min) / (max - min || 1)) * (plotEnd - plotStart);
	}

	function rowCenter(index: number) {
		return axisHeight + index * rowHeight + rowHeight / 2;
	}

	function formatValue(value: number | null) {
		return value === null ? '-' : valueFormat(value);
	}

	/** Places the lower value's label left of its dot and the higher one's to the right. */
	function valueLabels(row: DumbbellRow) {
		const labels: { series: 'a' | 'b'; value: number; x: number; anchor: 'start' | 'end' }[] = [];
		const { a, b } = row;
		if (b !== null) {
			const leftOfDot = compare && a !== null && b < a;
			labels.push({
				series: 'b',
				value: b,
				x: xScale(b) + (leftOfDot ? -10 : 10),
				anchor: leftOfDot ? 'end' : 'start'
			});
		}
		if (compare && a !== null && a !== b) {
			const leftOfDot = b !== null && a < b;
			labels.push({
				series: 'a',
				value: a,
				x: xScale(a) + (leftOfDot ? -10 : 10),
				anchor: leftOfDot ? 'end' : 'start'
			});
		}
		return labels;
	}

	function changeText(row: DumbbellRow) {
		const change = dumbbellChange(row);
		if (change === null) return row.note ?? '-';
		if (change > 0) return `▲ ${formatSignedChange(change)}`;
		if (change < 0) return `▼ ${formatSignedChange(change)}`;
		return formatSignedChange(change);
	}

	function changeClass(row: DumbbellRow) {
		const change = dumbbellChange(row);
		if (change === null || change === 0) return 'fill-muted-foreground';
		return change > 0 ? 'fill-success-emphasis' : 'fill-destructive-emphasis';
	}

	function changeSummary(row: DumbbellRow) {
		const change = dumbbellChange(row);
		if (change === null) return row.note ?? 'no change available';
		if (change === 0) return 'no change';
		return `${change > 0 ? 'up' : 'down'} ${Math.abs(change).toFixed(1)} points`;
	}

	function rowLabel(row: DumbbellRow) {
		if (!compare) return `${row.label}: ${seriesB} ${formatValue(row.b)}`;
		return `${row.label}: ${seriesA} ${formatValue(row.a)}, ${seriesB} ${formatValue(row.b)}, ${changeSummary(row)}`;
	}

	function tooltipX(row: DumbbellRow) {
		const values = [row.a, row.b].filter((value): value is number => value !== null);
		return values.length > 0 ? xScale(Math.max(...values)) : (plotStart + plotEnd) / 2;
	}
</script>

<svelte:window
	onkeydown={(event) => {
		if (event.key === 'Escape') {
			hovered = null;
			focused = null;
		}
	}}
/>

{#snippet rowBody(row: DumbbellRow, index: number)}
	{@const cy = rowCenter(index)}
	<rect
		x="0"
		y={cy - rowHeight / 2 + 1}
		width={svgWidth}
		height={rowHeight - 2}
		rx="6"
		fill="hsl(var(--muted) / 0.6)"
		stroke={focused === row.key ? 'hsl(var(--ring))' : 'none'}
		stroke-width="2"
		class="motion-safe:transition-opacity"
		opacity={activeKey === row.key ? 1 : 0}
	/>
	<text
		x={labelWidth}
		y={cy}
		dy="0.35em"
		text-anchor="end"
		class={cn(
			'fill-foreground text-[12px]',
			row.href && 'underline-offset-2 group-hover:underline'
		)}
	>
		{truncateLabel(row.label, maxLabelChars)}
	</text>
	{#if compare && row.a !== null && row.b !== null}
		<line
			x1={xScale(row.a)}
			x2={xScale(row.b)}
			y1={cy}
			y2={cy}
			stroke="hsl(var(--muted-foreground) / 0.35)"
			stroke-width="6"
			stroke-linecap="round"
		/>
	{/if}
	{#if compare && row.a !== null}
		<circle
			data-dumbbell-dot="a"
			cx={xScale(row.a)}
			{cy}
			r="6"
			fill="var(--dumbbell-a)"
			stroke="hsl(var(--background))"
			stroke-width="2"
		/>
	{/if}
	{#if row.b !== null}
		<circle
			data-dumbbell-dot="b"
			cx={xScale(row.b)}
			{cy}
			r="6"
			fill="var(--dumbbell-b)"
			stroke="hsl(var(--background))"
			stroke-width="2"
		/>
	{/if}
	{#each valueLabels(row) as value (value.series)}
		<text
			x={value.x}
			y={cy}
			dy="0.35em"
			text-anchor={value.anchor}
			class={cn(
				'text-[11px] tabular-nums',
				value.series === 'b' ? 'fill-foreground font-medium' : 'fill-muted-foreground'
			)}
		>
			{value.value.toFixed(1)}
		</text>
	{/each}
	{#if compare}
		<text
			data-dumbbell-change
			x={svgWidth - 4}
			y={cy}
			dy="0.35em"
			text-anchor="end"
			class={cn('text-[11px] font-medium tabular-nums', changeClass(row))}
		>
			{changeText(row)}
		</text>
	{/if}
{/snippet}

<figure class="dumbbell space-y-3" aria-label={label}>
	<div class="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
		<ul class="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-muted-foreground">
			{#if compare}
				<li class="flex items-center gap-1.5">
					<span class="size-2.5 rounded-full bg-(--dumbbell-a)" aria-hidden="true"></span>
					{seriesA}
				</li>
			{/if}
			<li class="flex items-center gap-1.5">
				<span class="size-2.5 rounded-full bg-(--dumbbell-b)" aria-hidden="true"></span>
				{seriesB}
			</li>
		</ul>
		<div class="flex flex-wrap items-center gap-2">
			{#if compare}
				<div class="flex items-center gap-1" role="group" aria-label="Sort rows">
					<span class="text-xs text-muted-foreground">Sort</span>
					<Button
						size="sm"
						variant={sort === 'latest' ? 'secondary' : 'ghost'}
						aria-pressed={sort === 'latest'}
						onclick={() => (sort = 'latest')}
					>
						Latest
					</Button>
					<Button
						size="sm"
						variant={sort === 'change' ? 'secondary' : 'ghost'}
						aria-pressed={sort === 'change'}
						onclick={() => (sort = 'change')}
					>
						Change
					</Button>
				</div>
			{/if}
			<Button
				size="sm"
				variant="outline"
				aria-pressed={showTable}
				aria-controls={`${id}-view`}
				onclick={() => (showTable = !showTable)}
			>
				Table
			</Button>
		</div>
	</div>

	<div id={`${id}-view`}>
		{#if ordered.length === 0}
			<p class="py-8 text-center text-xs text-muted-foreground">No values to show.</p>
		{:else if showTable}
			<Table.Root>
				<Table.Caption class="sr-only">{label}</Table.Caption>
				<Table.Header>
					<Table.Row>
						<Table.Head>{labelHeading}</Table.Head>
						{#if compare}<Table.Head class="text-right">{seriesA}</Table.Head>{/if}
						<Table.Head class="text-right">{seriesB}</Table.Head>
						{#if compare}<Table.Head class="text-right">Change</Table.Head>{/if}
					</Table.Row>
				</Table.Header>
				<Table.Body>
					{#each ordered as row (row.key)}
						{@const change = dumbbellChange(row)}
						<Table.Row>
							<Table.Cell class="whitespace-normal">
								{#if row.href}
									<!-- eslint-disable-next-line svelte/no-navigation-without-resolve -- callers pass resolved hrefs -->
									<a class="underline-offset-4 hover:text-primary hover:underline" href={row.href}
										>{row.label}</a
									>
								{:else}
									{row.label}
								{/if}
							</Table.Cell>
							{#if compare}
								<Table.Cell class="text-right tabular-nums">{formatValue(row.a)}</Table.Cell>
							{/if}
							<Table.Cell class="text-right tabular-nums">{formatValue(row.b)}</Table.Cell>
							{#if compare}
								<Table.Cell
									class={cn(
										'text-right tabular-nums',
										change === null || change === 0
											? 'text-muted-foreground'
											: change > 0
												? 'text-success-emphasis'
												: 'text-destructive-emphasis'
									)}
								>
									{change === null ? (row.note ?? '-') : formatSignedChange(change)}
								</Table.Cell>
							{/if}
						</Table.Row>
					{/each}
				</Table.Body>
			</Table.Root>
		{:else}
			<div class="relative" bind:clientWidth={width} data-dumbbell-chart>
				<svg
					viewBox="0 0 {svgWidth} {svgHeight}"
					class="block w-full"
					role="group"
					aria-label={`${label}. Focus a row to view its values.`}
				>
					{#each ticks as tick (tick)}
						<line
							x1={xScale(tick)}
							x2={xScale(tick)}
							y1={axisHeight - 4}
							y2={svgHeight - bottomPadding}
							stroke="hsl(var(--border))"
							stroke-width="1"
						/>
						<text
							x={xScale(tick)}
							y="12"
							text-anchor="middle"
							class="fill-muted-foreground text-[10px] tabular-nums"
							aria-hidden="true">{tick}</text
						>
					{/each}
					{#if compare}
						<text
							x={svgWidth - 4}
							y="12"
							text-anchor="end"
							class="fill-muted-foreground text-[10px]"
							aria-hidden="true">Change</text
						>
					{/if}
					{#each ordered as row, index (row.key)}
						{#if row.href}
							<!-- eslint-disable svelte/no-navigation-without-resolve -- callers pass resolved hrefs -->
							<a
								href={row.href}
								data-dumbbell-row={row.key}
								class="group outline-none"
								aria-label={rowLabel(row)}
								aria-describedby={activeKey === row.key ? `${id}-tooltip` : undefined}
								onmouseenter={() => (hovered = row.key)}
								onmouseleave={() => (hovered = null)}
								onfocus={() => (focused = row.key)}
								onblur={() => (focused = null)}
							>
								<title>{row.label}</title>
								{@render rowBody(row, index)}
							</a>
							<!-- eslint-enable svelte/no-navigation-without-resolve -->
						{:else}
							<!-- svelte-ignore a11y_no_noninteractive_tabindex (rows are focusable so keyboard users can reach the value tooltip) -->
							<g
								role="img"
								tabindex="0"
								data-dumbbell-row={row.key}
								class="outline-none"
								aria-label={rowLabel(row)}
								aria-describedby={activeKey === row.key ? `${id}-tooltip` : undefined}
								onmouseenter={() => (hovered = row.key)}
								onmouseleave={() => (hovered = null)}
								onfocus={() => (focused = row.key)}
								onblur={() => (focused = null)}
							>
								<title>{row.label}</title>
								{@render rowBody(row, index)}
							</g>
						{/if}
					{/each}
				</svg>
				{#if active}
					{@const activeChange = dumbbellChange(active)}
					<div
						id={`${id}-tooltip`}
						role="tooltip"
						class="dumbbell-tooltip pointer-events-none absolute z-10 min-w-36 rounded-md border bg-popover px-3 py-2 text-popover-foreground shadow-md"
						style:left={`clamp(76px, ${(tooltipX(active) / svgWidth) * 100}%, calc(100% - 76px))`}
						style:top={`${(rowCenter(activeIndex) / svgHeight) * 100}%`}
						style:transform={`translate(-50%, ${activeIndex === 0 ? '20px' : 'calc(-100% - 20px)'})`}
					>
						<div class="text-xs font-medium">{active.label}</div>
						<dl class="mt-1 space-y-0.5 text-[11px] tabular-nums">
							{#if compare}
								<div class="flex items-center justify-between gap-4">
									<dt class="flex items-center gap-1.5 text-muted-foreground">
										<span class="size-2 rounded-full bg-(--dumbbell-a)" aria-hidden="true"></span>
										{seriesA}
									</dt>
									<dd>{formatValue(active.a)}</dd>
								</div>
							{/if}
							<div class="flex items-center justify-between gap-4">
								<dt class="flex items-center gap-1.5 text-muted-foreground">
									<span class="size-2 rounded-full bg-(--dumbbell-b)" aria-hidden="true"></span>
									{seriesB}
								</dt>
								<dd class="font-semibold">{formatValue(active.b)}</dd>
							</div>
							{#if compare}
								<div class="flex items-center justify-between gap-4 border-t pt-1">
									<dt class="text-muted-foreground">Change</dt>
									<dd>
										{activeChange === null
											? (active.note ?? '-')
											: `${formatSignedChange(activeChange)} pts`}
									</dd>
								</div>
							{/if}
						</dl>
					</div>
				{/if}
			</div>
		{/if}
	</div>
</figure>

<style>
	/* Colourblind-safe pair, slightly deeper in dark mode to keep contrast on dark surfaces. */
	.dumbbell {
		--dumbbell-a: #eb6834;
		--dumbbell-b: #2a78d6;
	}

	:global(.dark) .dumbbell {
		--dumbbell-a: #d95926;
		--dumbbell-b: #3987e5;
	}

	@keyframes tooltip-enter {
		from {
			opacity: 0;
			translate: 0 4px;
		}
		to {
			opacity: 1;
			translate: 0 0;
		}
	}

	@media (prefers-reduced-motion: no-preference) {
		.dumbbell-tooltip {
			animation: tooltip-enter 140ms ease-out;
			transition:
				left 120ms ease-out,
				top 120ms ease-out;
		}
	}
</style>
