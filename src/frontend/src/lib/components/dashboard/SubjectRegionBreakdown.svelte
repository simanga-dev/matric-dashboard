<script lang="ts">
	import type { SubjectRegionBreakdown } from '$lib/types/dashboard';
	import { toTitleCase } from '$lib/utils';

	/** Region shares of learners who wrote, with hover details and slice drill-in. */
	interface Props {
		rows: SubjectRegionBreakdown[];
		/** Region level shown in the chart label. */
		kind: 'province' | 'district';
		/** Currently selected region. */
		selected?: string | null;
		onSelect: (name: string) => void;
	}

	let { rows, kind, selected = null, onSelect }: Props = $props();

	let ordered = $derived(
		[...rows].sort((a, b) => {
			const left = a.percentAchieved ?? -1;
			const right = b.percentAchieved ?? -1;
			if (right !== left) return right - left;
			return a.name.localeCompare(b.name);
		})
	);

	let label = $derived(kind === 'province' ? 'Province' : 'District');
	let totalWrote = $derived(ordered.reduce((sum, row) => sum + Math.max(0, row.totalWrote), 0));

	const radius = 70;
	const circumference = 2 * Math.PI * radius;
	const center = 100;

	let slices = $derived.by(() => {
		let offset = 0;
		return ordered.map((row, index) => {
			const share = totalWrote > 0 ? Math.max(0, row.totalWrote) / totalWrote : 0;
			const length = share * circumference;
			const slice = {
				row,
				share,
				length,
				offset,
				alpha: 1 - index * (0.72 / Math.max(1, ordered.length - 1))
			};
			offset += length;
			return slice;
		});
	});

	let hovered = $state<string | null>(null);
	let hoveredSlice = $derived(slices.find((slice) => slice.row.name === hovered) ?? null);

	function slicePaint(alpha: number) {
		return `hsl(var(--primary) / ${alpha.toFixed(2)})`;
	}

	function formatShare(share: number) {
		const percent = share * 100;
		return percent > 0 && percent < 1 ? '<1%' : `${percent.toFixed(1)}%`;
	}

	function formatRate(rate: number | null) {
		return rate === null ? '-' : `${rate.toFixed(1)}%`;
	}

	function handleKey(event: KeyboardEvent, name: string) {
		if (event.key === 'Enter' || event.key === ' ') {
			event.preventDefault();
			onSelect(name);
		}
	}
</script>

<figure class="space-y-5" aria-label={`${label} share of learners who wrote`}>
	{#if totalWrote > 0}
		<div class="relative mx-auto w-72 max-w-full">
			<svg
				viewBox="0 0 200 200"
				class="block w-full"
				role="group"
				aria-label={`Share of learners who wrote by ${kind}: ${slices
					.map((slice) => `${toTitleCase(slice.row.name)} ${formatShare(slice.share)}`)
					.join(', ')}`}
			>
				<circle
					cx={center}
					cy={center}
					r={radius}
					fill="none"
					stroke="hsl(var(--muted))"
					stroke-width="28"
				/>
				{#each slices as slice (slice.row.name)}
					{#if slice.length > 0.01}
						<circle
							data-region-slice={slice.row.name}
							role="button"
							tabindex="0"
							aria-label={`Show ${toTitleCase(slice.row.name)}: ${formatShare(slice.share)} of learners wrote, ${formatRate(slice.row.percentAchieved)} pass rate`}
							aria-current={slice.row.name === selected ? 'true' : undefined}
							onmouseenter={() => (hovered = slice.row.name)}
							onmouseleave={() => (hovered = null)}
							onfocus={() => (hovered = slice.row.name)}
							onblur={() => (hovered = null)}
							onclick={() => onSelect(slice.row.name)}
							onkeydown={(event) => handleKey(event, slice.row.name)}
							cx={center}
							cy={center}
							r={radius}
							fill="none"
							stroke={slicePaint(slice.alpha)}
							stroke-width="28"
							stroke-dasharray={`${Math.max(slice.length - 2, 0.2)} ${circumference}`}
							stroke-dashoffset={-slice.offset}
							transform={`rotate(-90 ${center} ${center})`}
							class="cursor-pointer motion-safe:transition-opacity"
							pointer-events="visibleStroke"
							opacity={hovered && hovered !== slice.row.name ? 0.45 : 1}
						>
							<title>
								{toTitleCase(slice.row.name)}: {formatShare(slice.share)} of learners wrote ·
								{formatRate(slice.row.percentAchieved)} pass rate
							</title>
						</circle>
					{/if}
				{/each}
				{#key hoveredSlice?.row.name ?? null}
					<g class="chart-details" pointer-events="none">
						<text
							x={center}
							y={hoveredSlice ? 90 : 94}
							text-anchor="middle"
							class="fill-muted-foreground text-[9px]"
						>
							{hoveredSlice ? toTitleCase(hoveredSlice.row.name) : 'Learners who wrote'}
						</text>
						<text
							x={center}
							y={hoveredSlice ? 110 : 114}
							text-anchor="middle"
							class="fill-foreground text-lg font-semibold tabular-nums"
						>
							{hoveredSlice ? formatShare(hoveredSlice.share) : totalWrote.toLocaleString()}
						</text>
						{#if hoveredSlice}
							<text
								x={center}
								y={126}
								text-anchor="middle"
								class="fill-muted-foreground text-[9px]"
							>
								{formatRate(hoveredSlice.row.percentAchieved)} pass rate
							</text>
						{:else}
							<text
								x={center}
								y={130}
								text-anchor="middle"
								class="fill-muted-foreground text-[9px]"
							>
								{ordered.length}
								{ordered.length === 1 ? kind : `${kind}s`}
							</text>
						{/if}
					</g>
				{/key}
			</svg>
		</div>
	{:else}
		<p class="py-8 text-center text-xs text-muted-foreground">No learner counts for this year.</p>
	{/if}
</figure>

<style>
	@media (prefers-reduced-motion: no-preference) {
		.chart-details {
			animation: reveal-details 180ms ease-out;
		}
	}

	@keyframes reveal-details {
		from {
			opacity: 0;
			transform: translateY(3px);
		}
		to {
			opacity: 1;
			transform: translateY(0);
		}
	}
</style>
