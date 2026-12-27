# Effect Designer

[English](effect-designer.md) · [简体中文](../zh-cn/effect-designer.md) · [All guides](README.md)

Click **Effect Designer** on the welcome screen or choose **Edit → Effect Designer** in the workbench. The block canvas opens in a separate window. You can work with a sample subtitle before opening a project.

## Make letters rise one at a time

1. Choose **My designs → New design** and name it “Rising letters”. The new design groups text by grapheme and uses ping-pong playback. Its **Segment** starts empty.
2. Select the **Segment** and click **Rise** under **Actions** on the left, or drag **Rise** into the segment. Each letter in the preview lifts and returns to its starting point.
3. Click `60ms` in **Stagger** on the canvas, type `100ms` and press Enter. Each letter now starts 0.1 seconds after the previous one. Press Esc to cancel an entry. To move the entire line together, open the **Grouping** dropdown and select **Whole group**.
4. Click **Save**. Edits also save automatically as a draft. Reopen it under **My designs**. To start from existing work, choose a built-in example there, or go to **Edit → Resource Library → Effect Scripts** and click **Copy to Effect Designer** under **Built-in** or **My scripts**. The original script stays intact.

## Edit and preview

- Pick the property, value mode or interpolation from the dropdowns in a **Keyframe**. To lift the text higher, click `Y -20` and enter `-38`. Tab and Shift+Tab move between fields on the same line. Clear an optional repeat count, cycle or loop step to remove it.
- Click the arrow on a container block to expand or fold it in place. Double-click the container title to open its own canvas. Use the path above the canvas to return. Drag the empty canvas to pan or hold Cmd/Ctrl and scroll to zoom.
- Select a block to edit expressions as **Blocks** or a **Formula** on the right. You can also edit the **Script directive** directly. An incomplete formula keeps the last valid preview. Click **Locate issue** to find the affected block.
- In **Sample subtitle**, edit the text and duration or turn on **Karaoke**. Open **Preview parameters** to choose a style and try script parameters. Drag the slider to scrub or select a keyframe with a numeric progress value to jump to the same fraction of the whole preview. Stagger, repeats and ping-pong playback can put individual letters at different times.
- When you open the designer from the workbench, select clips in the timeline and switch the preview to **Selected clips**. Enable **Video** when available to see the background. The preview uses the project's existing styles, timing and effects without editing the project or moving the workbench playhead.

## Reuse and update blocks

Select a complete action, branch or segment and click **Wrap**. To include consecutive blocks at the same level, choose the last one under **Include through**. Enter a name and version, select the inputs to expose, set their names and defaults, then click **Save to library**. To reuse the block, select an insertion point and click the version you want under **My blocks**.

Editing the contents affects only that occurrence. Choose **Restore original** to discard local changes, **Save new version** to make changes available to other designs, or **Save a copy** to maintain a separate block. Existing references keep their pinned versions.

- To **update one occurrence**, select the block and choose a target under **Compare versions**. Review **Original**, **Local changes** and **Incoming**. Compatible edits merge automatically. Choose a side for each conflict, scrub the synchronized previews to compare the current and merged results, then click **Confirm update**.
- To **update several designs**, open **Versions**, choose a target on the same branch and check the designs. Click **Update ready references in selected designs**. Conflicting references stay under **Pending changes and history** for later review. Reverting a batch affects only designs that have not been edited since the update.

## Share and publish

Choose an export format under **Files**. To open a file, choose **Import a design, block or script**.

| File | When to use it |
|---|---|
| `.aegidesign` | Continue editing a design with all required blocks and dependencies. On import, check the blocks you want in your library and click **Open a copy**. Unchecked blocks remain editable in the design. Different contents for the same block and version are kept on separate branches. |
| `.aegiblock` | Share the selected block's pinned version and dependencies. To include local changes, save and select a new version first. The recipient can review it and click **Add to library**. |
| `.aegifx` | Exchange standard v3 source with the [script editor](effect-dsl.md). Export expands custom blocks. Importing the script again does not restore version links. |

Once the design passes validation, click **Publish preset**. In the workbench, select a clip, choose the new card in **Effect presets** and click **Add effect**.

Saving updates the draft. Publish again to update the preset. If the preset was edited elsewhere or deleted, review the differences and choose **Publish as a new preset**. Each effect already added to a clip keeps its own source and parameters through later publications.

## Customize the canvas

Open **Settings → General → Effect designer canvas**. Choose the canvas background and grid color, toggle **Show grid**, enter a positive whole number for grid spacing in pixels and click **Apply**. These settings affect only the editing canvas.
