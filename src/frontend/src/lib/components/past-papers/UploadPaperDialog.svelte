<script lang="ts">
	import * as Dialog from '$lib/components/ui/dialog';
	import * as Select from '$lib/components/ui/select';
	import { Button } from '$lib/components/ui/button';
	import { Input } from '$lib/components/ui/input';
	import { Label } from '$lib/components/ui/label';
	import { FieldError } from '$lib/components/common';
	import { toast } from '$lib/components/ui/sonner';
	import LoaderCircle from '@lucide/svelte/icons/loader-circle';
	import Upload from '@lucide/svelte/icons/upload';
	import { invalidateAll } from '$app/navigation';
	import { getErrorMessage, handleMutationError } from '$lib/api';
	import { uploadPastPaper } from '$lib/api/past-papers';
	import { createCooldown, createFieldShakes } from '$lib/state';
	import type { PastPaperSession } from '$lib/types/past-papers';
	import * as m from '$lib/paraglide/messages';
	import { sessionLabels } from './papers';
	import {
		MAX_PAST_PAPER_TITLE_LENGTH,
		PAST_PAPER_SESSIONS,
		PAST_PAPER_SUBJECTS,
		checkPdfFile,
		titleFromFileName,
		uploadYears,
		type PdfFileProblem
	} from './upload';

	interface Props {
		open: boolean;
	}

	let { open = $bindable() }: Props = $props();

	type Field = 'file' | 'subject' | 'year' | 'session' | 'fileName';
	const FIELDS: readonly Field[] = ['file', 'subject', 'year', 'session', 'fileName'];

	const years = uploadYears(new Date());
	const defaultYear = String(new Date().getFullYear());

	let file = $state<File | null>(null);
	let subject = $state('');
	let year = $state(defaultYear);
	let session = $state('');
	let fileName = $state('');
	let autoFileName = '';
	let fileInputKey = $state(0);
	let isUploading = $state(false);
	let fieldErrors = $state<Partial<Record<Field, string>>>({});
	const cooldown = createCooldown();
	const fieldShakes = createFieldShakes();

	function fileProblemMessage(problem: PdfFileProblem): string {
		switch (problem) {
			case 'notPdf':
				return m.pastPapers_upload_fileNotPdf();
			case 'empty':
				return m.pastPapers_upload_fileEmpty();
			case 'tooLarge':
				return m.pastPapers_upload_fileTooLarge();
		}
	}

	function resetForm() {
		file = null;
		subject = '';
		year = defaultYear;
		session = '';
		fileName = '';
		autoFileName = '';
		fieldErrors = {};
		fileInputKey++;
	}

	function showErrors(errors: Partial<Record<Field, string>>) {
		fieldErrors = errors;
		fieldShakes.triggerFields(Object.keys(errors));
	}

	function handleFileChange(event: Event) {
		const input = event.currentTarget as HTMLInputElement;
		const chosen = input.files?.[0] ?? null;
		file = chosen;
		fieldErrors = { ...fieldErrors, file: undefined };
		if (!chosen) return;

		const problem = checkPdfFile(chosen);
		if (problem) {
			fieldErrors = { ...fieldErrors, file: fileProblemMessage(problem) };
			fieldShakes.triggerFields(['file']);
			return;
		}

		// Prefill the title unless the user already typed their own.
		if (!fileName.trim() || fileName === autoFileName) {
			autoFileName = titleFromFileName(chosen.name);
			fileName = autoFileName;
		}
	}

	function validate(): Partial<Record<Field, string>> {
		const errors: Partial<Record<Field, string>> = {};
		if (!file) {
			errors.file = m.pastPapers_upload_fileRequired();
		} else {
			const problem = checkPdfFile(file);
			if (problem) errors.file = fileProblemMessage(problem);
		}
		if (!subject) errors.subject = m.pastPapers_upload_subjectRequired();
		if (!session) errors.session = m.pastPapers_upload_sessionRequired();
		return errors;
	}

	function applyValidationErrors(errors: Record<string, string>) {
		const known: Partial<Record<Field, string>> = {};
		const other: string[] = [];
		for (const [key, message] of Object.entries(errors)) {
			// Nested file rules arrive as "file.Length" / "file.FileName".
			const field = key.split('.')[0] ?? key;
			if ((FIELDS as readonly string[]).includes(field)) known[field as Field] ??= message;
			else other.push(message);
		}
		showErrors(known);
		if (other.length > 0) toast.error(m.pastPapers_upload_error(), { description: other[0] });
	}

	async function handleSubmit(event: Event) {
		event.preventDefault();
		const errors = validate();
		if (Object.keys(errors).length > 0 || !file) {
			showErrors(errors);
			return;
		}

		isUploading = true;
		fieldErrors = {};

		try {
			const result = await uploadPastPaper({
				file,
				subject,
				year: Number(year),
				session: session as PastPaperSession,
				fileName
			});

			if (result.ok) {
				toast.success(m.pastPapers_upload_success(), {
					description: m.pastPapers_upload_successDescription({ title: result.paper.title })
				});
				resetForm();
				open = false;
				await invalidateAll();
				return;
			}

			const { response, error } = result;
			switch (response.status) {
				case 401:
					toast.error(m.pastPapers_upload_unauthorized());
					return;
				case 403:
					toast.error(m.pastPapers_upload_forbidden());
					return;
				case 409:
					showErrors({ fileName: m.pastPapers_upload_conflict() });
					return;
				case 413:
					showErrors({ file: m.pastPapers_upload_requestTooLarge() });
					return;
				case 502:
				case 503:
					toast.error(m.pastPapers_upload_error(), {
						description: m.pastPapers_upload_unavailable()
					});
					return;
			}

			handleMutationError(response, error, {
				cooldown,
				fallback: m.pastPapers_upload_error(),
				onValidationError: applyValidationErrors,
				onError() {
					toast.error(m.pastPapers_upload_error(), {
						description: getErrorMessage(error, m.pastPapers_upload_unavailable())
					});
				}
			});
		} catch {
			toast.error(m.pastPapers_upload_error());
		} finally {
			isUploading = false;
		}
	}
</script>

<Dialog.Root bind:open onOpenChange={(isOpen) => !isOpen && !isUploading && resetForm()}>
	<Dialog.Content class="sm:max-w-lg">
		<Dialog.Header>
			<Dialog.Title>{m.pastPapers_upload_title()}</Dialog.Title>
			<Dialog.Description>{m.pastPapers_upload_description()}</Dialog.Description>
		</Dialog.Header>

		<form onsubmit={handleSubmit} novalidate>
			<div class="space-y-4 py-4">
				<div class="space-y-1.5">
					<Label for="paper-file">{m.pastPapers_upload_file()}</Label>
					{#key fileInputKey}
						<Input
							id="paper-file"
							type="file"
							accept="application/pdf,.pdf"
							disabled={isUploading}
							onchange={handleFileChange}
							class={fieldShakes.class('file')}
							aria-invalid={!!fieldErrors.file}
							aria-describedby={fieldErrors.file ? 'paper-file-error' : 'paper-file-hint'}
						/>
					{/key}
					{#if fieldErrors.file}
						<FieldError id="paper-file-error" message={fieldErrors.file} />
					{:else}
						<p id="paper-file-hint" class="text-xs text-muted-foreground">
							{m.pastPapers_upload_fileHint()}
						</p>
					{/if}
				</div>

				<div class="space-y-1.5">
					<Label for="paper-subject">{m.pastPapers_upload_subject()}</Label>
					<Select.Root type="single" bind:value={subject} disabled={isUploading}>
						<Select.Trigger
							id="paper-subject"
							class={fieldShakes.class('subject')}
							aria-invalid={!!fieldErrors.subject}
							aria-describedby={fieldErrors.subject ? 'paper-subject-error' : undefined}
						>
							{#if subject}
								<span>{subject}</span>
							{:else}
								<span class="text-muted-foreground">
									{m.pastPapers_upload_subjectPlaceholder()}
								</span>
							{/if}
						</Select.Trigger>
						<Select.Content class="max-h-72">
							{#each PAST_PAPER_SUBJECTS as option (option)}
								<Select.Item value={option}>{option}</Select.Item>
							{/each}
						</Select.Content>
					</Select.Root>
					<FieldError id="paper-subject-error" message={fieldErrors.subject} />
				</div>

				<div class="grid gap-4 sm:grid-cols-2">
					<div class="space-y-1.5">
						<Label for="paper-year">{m.pastPapers_upload_year()}</Label>
						<Select.Root type="single" bind:value={year} disabled={isUploading}>
							<Select.Trigger
								id="paper-year"
								class={fieldShakes.class('year')}
								aria-invalid={!!fieldErrors.year}
								aria-describedby={fieldErrors.year ? 'paper-year-error' : undefined}
							>
								<span>{year}</span>
							</Select.Trigger>
							<Select.Content class="max-h-72">
								{#each years as option (option)}
									<Select.Item value={String(option)}>{option}</Select.Item>
								{/each}
							</Select.Content>
						</Select.Root>
						<FieldError id="paper-year-error" message={fieldErrors.year} />
					</div>

					<div class="space-y-1.5">
						<Label for="paper-session">{m.pastPapers_upload_session()}</Label>
						<Select.Root type="single" bind:value={session} disabled={isUploading}>
							<Select.Trigger
								id="paper-session"
								class={fieldShakes.class('session')}
								aria-invalid={!!fieldErrors.session}
								aria-describedby={fieldErrors.session ? 'paper-session-error' : undefined}
							>
								{#if session}
									<span>{sessionLabels[session as PastPaperSession]}</span>
								{:else}
									<span class="text-muted-foreground">
										{m.pastPapers_upload_sessionPlaceholder()}
									</span>
								{/if}
							</Select.Trigger>
							<Select.Content>
								{#each PAST_PAPER_SESSIONS as option (option)}
									<Select.Item value={option}>{sessionLabels[option]}</Select.Item>
								{/each}
							</Select.Content>
						</Select.Root>
						<FieldError id="paper-session-error" message={fieldErrors.session} />
					</div>
				</div>

				<div class="space-y-1.5">
					<Label for="paper-title">{m.pastPapers_upload_fileName()}</Label>
					<Input
						id="paper-title"
						bind:value={fileName}
						maxlength={MAX_PAST_PAPER_TITLE_LENGTH}
						disabled={isUploading}
						class={fieldShakes.class('fileName')}
						aria-invalid={!!fieldErrors.fileName}
						aria-describedby={fieldErrors.fileName ? 'paper-title-error' : 'paper-title-hint'}
					/>
					{#if fieldErrors.fileName}
						<FieldError id="paper-title-error" message={fieldErrors.fileName} />
					{:else}
						<p id="paper-title-hint" class="text-xs text-muted-foreground">
							{m.pastPapers_upload_fileNameHint()}
						</p>
					{/if}
				</div>
			</div>

			<Dialog.Footer class="flex-col-reverse gap-2 sm:flex-row sm:justify-end">
				<Button
					variant="outline"
					type="button"
					class="w-full sm:w-auto"
					disabled={isUploading}
					onclick={() => (open = false)}
				>
					{m.common_cancel()}
				</Button>
				<Button type="submit" class="w-full sm:w-auto" disabled={isUploading || cooldown.active}>
					{#if cooldown.active}
						{m.common_waitSeconds({ seconds: cooldown.remaining })}
					{:else if isUploading}
						<LoaderCircle class="size-4 motion-safe:animate-spin" />
						{m.pastPapers_upload_uploading()}
					{:else}
						<Upload class="size-4" />
						{m.pastPapers_upload_submit()}
					{/if}
				</Button>
			</Dialog.Footer>
		</form>
	</Dialog.Content>
</Dialog.Root>
