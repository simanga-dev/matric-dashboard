<script lang="ts">
	import { Button } from '$lib/components/ui/button';
	import { pastPaperFileUrl } from '$lib/api/past-papers';
	import { cn } from '$lib/utils';
	import type { PastPaper } from '$lib/types/past-papers';
	import Download from '@lucide/svelte/icons/download';
	import Eye from '@lucide/svelte/icons/eye';
	import FileCheck from '@lucide/svelte/icons/file-check';
	import PaperThumbnail from './PaperThumbnail.svelte';
	import {
		categoryStyles,
		formatFileSize,
		isPreviewable,
		kindLabels,
		languageLabels,
		paperLabel,
		sessionLabels,
		subjectCategory
	} from './papers';

	interface Props {
		paper: PastPaper;
		onPreview: (paper: PastPaper) => void;
		onMemo: (paper: PastPaper) => void;
	}

	let { paper, onPreview, onMemo }: Props = $props();

	const theme = $derived(categoryStyles[subjectCategory(paper.subject)]);
	const title = $derived(`${paper.subject} · ${paperLabel(paper)}`);
	const session = $derived(`${sessionLabels[paper.session]} ${paper.year}`);
	const previewable = $derived(isPreviewable(paper));
	const isQuestionPaper = $derived(paper.kind === 'QuestionPaper');
	const documentLabel = $derived(
		paper.language
			? `${kindLabels[paper.kind]} · ${languageLabels[paper.language]}`
			: kindLabels[paper.kind]
	);
</script>

<article
	class="group flex flex-col overflow-hidden rounded-lg border bg-card text-foreground transition-colors duration-200 hover:border-primary/30"
>
	<div class="flex gap-3 p-3">
		<div
			class="h-[88px] w-16 shrink-0 overflow-hidden rounded-md border bg-muted/40 shadow-xs transition-transform duration-200 motion-safe:group-hover:-translate-y-0.5"
		>
			{#if previewable}
				<button
					type="button"
					class="block h-full w-full focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring"
					onclick={() => onPreview(paper)}
					aria-label={`Preview ${title}, ${session}`}
				>
					<PaperThumbnail {paper} fill />
				</button>
			{:else}
				<PaperThumbnail {paper} fill />
			{/if}
		</div>

		<div class="flex min-w-0 flex-1 flex-col">
			<h3 class="line-clamp-2 text-sm leading-5 font-semibold tracking-tight">
				{#if previewable}
					<button
						type="button"
						class="text-left transition-colors hover:text-primary focus-visible:text-primary focus-visible:underline"
						onclick={() => onPreview(paper)}
					>
						{title}
					</button>
				{:else}
					{title}
				{/if}
			</h3>

			<dl class="mt-1 space-y-0.5 text-xs leading-4 text-muted-foreground">
				<div>
					<dt class="sr-only">Session</dt>
					<dd class="truncate">{session} · Grade {paper.grade}</dd>
				</div>
				<div>
					<dt class="sr-only">Document</dt>
					<dd class="truncate">{documentLabel}</dd>
				</div>
			</dl>

			<div class="mt-auto flex items-center gap-1.5 pt-2 text-[11px] text-muted-foreground">
				<span class={cn('size-1.5 shrink-0 rounded-full', theme.dotClass)} aria-hidden="true"
				></span>
				<span class="sr-only">File</span>
				<span class="truncate">
					{paper.fileType.toUpperCase()} · {formatFileSize(paper.sizeBytes)}
				</span>
			</div>
		</div>
	</div>

	<div class="flex items-center gap-1 border-t bg-muted/20 px-2 py-1">
		<Button
			variant="ghost"
			size="sm"
			class="h-7 gap-1.5 px-2 text-xs"
			disabled={!previewable}
			onclick={() => onPreview(paper)}
			aria-label={previewable ? `Preview ${title}` : `Preview not available for ${title}`}
			title={previewable ? 'Preview' : 'Preview not available for this file type'}
		>
			<Eye class="size-3.5" />
			Open
		</Button>
		{#if isQuestionPaper}
			<Button
				variant="ghost"
				size="sm"
				class="h-7 gap-1.5 px-2 text-xs"
				disabled={!paper.memoId}
				onclick={() => onMemo(paper)}
				aria-label={paper.memoId ? `Open memo for ${title}` : `No memo available for ${title}`}
				title={paper.memoId ? 'Open memo' : 'No memo available'}
			>
				<FileCheck class="size-3.5" />
				{paper.memoId ? 'Memo' : 'No memo'}
			</Button>
		{/if}
		<Button
			variant="ghost"
			size="icon-sm"
			class="ms-auto size-7"
			href={pastPaperFileUrl(paper.id, true)}
			download
			aria-label={`Download ${title}`}
			title="Download"
		>
			<Download class="size-3.5" />
		</Button>
	</div>
</article>
