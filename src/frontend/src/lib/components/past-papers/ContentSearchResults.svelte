<script lang="ts">
	import { Button } from '$lib/components/ui/button';
	import { pastPaperFileUrl } from '$lib/api/past-papers';
	import { cn } from '$lib/utils';
	import * as m from '$lib/paraglide/messages';
	import type { PastPaper, PastPaperSearchResult } from '$lib/types/past-papers';
	import CalendarDays from '@lucide/svelte/icons/calendar-days';
	import Download from '@lucide/svelte/icons/download';
	import FileCheck from '@lucide/svelte/icons/file-check';
	import PaperThumbnail from './PaperThumbnail.svelte';
	import { kindLabels, languageLabels, paperLabel, parseSnippet, sessionLabels } from './papers';

	interface Props {
		results: PastPaperSearchResult[];
		loading?: boolean;
		/** Opens the paper's preview, at a page when a hit was chosen. */
		onOpen: (paper: PastPaper, page: number | null) => void;
		onMemo: (paper: PastPaper) => void;
	}

	let { results, loading = false, onOpen, onMemo }: Props = $props();
</script>

<ul
	class={cn(
		'divide-y overflow-hidden rounded-lg border bg-card transition-opacity',
		loading && 'opacity-60'
	)}
>
	{#each results as result (result.paper.id)}
		{@const paper = result.paper}
		{@const title = `${paper.subject} · ${paperLabel(paper)}`}
		<li class="flex gap-3 p-2.5 sm:p-3">
			<button
				type="button"
				class="relative h-16 w-12 shrink-0 overflow-hidden rounded border bg-muted/40"
				onclick={() => onOpen(paper, result.hits[0]?.pageNumber ?? null)}
				aria-label={m.pastPapers_content_openPaper({ title })}
			>
				<PaperThumbnail {paper} compact />
			</button>

			<div class="min-w-0 flex-1 space-y-1.5">
				<div class="flex flex-wrap items-start justify-between gap-2">
					<div class="min-w-0">
						<p class="truncate text-sm font-medium">{title}</p>
						<p
							class="mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-[11px] text-muted-foreground"
						>
							<span class="inline-flex items-center gap-1">
								<CalendarDays class="size-3" aria-hidden="true" />
								{sessionLabels[paper.session]}
								{paper.year}
							</span>
							<span aria-hidden="true">·</span>
							<span>Grade {paper.grade}</span>
							{#if paper.language}
								<span aria-hidden="true">·</span>
								<span>{languageLabels[paper.language]}</span>
							{/if}
							{#if paper.kind !== 'QuestionPaper'}
								<span aria-hidden="true">·</span>
								<span>{kindLabels[paper.kind]}</span>
							{/if}
						</p>
					</div>

					<div class="flex shrink-0 items-center gap-1">
						<Button
							variant="outline"
							size="icon-sm"
							class="size-7 rounded-[4px]"
							href={pastPaperFileUrl(paper.id, true)}
							download
							aria-label={m.pastPapers_content_download({ title })}
							title={m.pastPapers_content_downloadShort()}
						>
							<Download class="size-3.5" />
						</Button>
						{#if paper.kind === 'QuestionPaper' && paper.memoId}
							<Button
								variant="outline"
								size="icon-sm"
								class="size-7 rounded-[4px]"
								onclick={() => onMemo(paper)}
								aria-label={m.pastPapers_content_memo({ title })}
								title={m.pastPapers_content_memoShort()}
							>
								<FileCheck class="size-3.5" />
							</Button>
						{/if}
					</div>
				</div>

				<ul class="space-y-1">
					{#each result.hits as hit (hit.pageNumber + hit.snippet)}
						<li>
							<button
								type="button"
								class="group flex w-full items-start gap-2 rounded-md p-1.5 text-start text-xs transition-colors hover:bg-muted/60"
								onclick={() => onOpen(paper, hit.pageNumber)}
								aria-label={m.pastPapers_content_openPage({ title, page: hit.pageNumber })}
							>
								<span
									class="mt-px shrink-0 rounded-[3px] border px-1.5 py-0.5 text-[10px] font-semibold text-muted-foreground tabular-nums group-hover:border-primary/40"
								>
									{m.pastPapers_content_page({ page: hit.pageNumber })}
								</span>
								<span class="line-clamp-3 text-muted-foreground">
									{#each parseSnippet(hit.snippet) as segment, i (i)}
										{#if segment.match}
											<mark class="rounded-[2px] bg-primary/15 px-0.5 font-medium text-foreground"
												>{segment.text}</mark
											>
										{:else}
											{segment.text}
										{/if}
									{/each}
								</span>
							</button>
						</li>
					{/each}
				</ul>
			</div>
		</li>
	{/each}
</ul>
