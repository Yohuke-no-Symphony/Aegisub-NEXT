# Effect Designer

[English](effect-designer.md) · [简体中文](../zh-cn/effect-designer.md) · [All guides](README.md)

Open **Edit → Resource Library → Effect Scripts**, select an effect under **My scripts** and click **Visual** to edit it with blocks. Switch back to **Script** to work on the same source as text. Both views share the name and the Save action. To edit a built-in effect, choose **Copy to my scripts** first.

To preview effects with a sample subtitle without opening a project, choose **Resource Library → Effect Scripts** on the welcome screen. To open a separate canvas, choose **Edit → Effect Designer** in the workbench.

In the library, **My scripts** and **Built-in** sit above the script list. In **Visual** mode, click the name or pencil above the canvas to rename the effect. In a narrow window, click the list button at the top left of the canvas to open the script list. Press Esc to close it.

## Make letters rise one at a time

1. In the separate window, choose **Effect Library → New effect**. Click the effect name or pencil in the middle of the title bar, enter “Rising letters” and confirm. The new effect groups text by grapheme and uses ping-pong playback. Its **Segment** starts empty.
2. Select the **Segment** and click **Rise** under **Actions** on the left, or drag **Rise** into the segment. Each letter in the preview lifts and returns to its starting point.
3. Click `60ms` in **Stagger** on the canvas, type `100ms` and press Enter. Each letter now starts 0.1 seconds after the previous one. Press Esc to cancel an entry. To move the entire line together, open the **Grouping** dropdown and select **Whole group**.
4. Click **Save** in the title bar. The separate window also saves automatically. Once your effect passes validation, it appears under **My scripts** in the Resource Library. You can continue editing it in either place. Hover over **Save** to check its status. Incomplete expressions stay in the open window while the library keeps the last valid script. You can cancel leaving to continue editing.

## Edit and preview

- Each text input and dropdown on the canvas shows the parameter name on the left and the editable value on the right. In **Fade in and out**, the default value and the **Normal** suggestion both start at `300ms`. Click either value to edit it independently.
- Click the name on a **Segment** or open **Identifier** in the inspector. Choose **Enter**, **Stay**, **Exit** or **Custom…**. Renaming a segment leaves its timing and playback order unchanged.
- Pick the property, value mode or interpolation from the dropdowns in a **Keyframe**. To lift the text higher, click `Y -20` and enter `-38`. Tab and Shift+Tab move between fields on the same line. Clear an optional repeat count, cycle or loop step to remove it.
- Click the arrow on a container block to expand or collapse it. Use **Collapse all** or **Expand all** above the canvas to change all containers at once. Double-click the container title to open its own canvas. Use the path above the canvas to return. Drag the empty canvas to pan or hold Cmd/Ctrl and scroll to zoom.
- Select a **Keyframe** to edit its **Progress** and values on the right. For example, an exit keyframe at 100% with **Original × factor** can use the parameter `scale` for its **Scale factor**. Defaults of 20% on both axes shrink the text to one fifth of its original width and height by the end of the exit. A temporary override appears separately under **Preview**. Choose **Fixed value** to start from the declared default and edit this keyframe independently.
- Click **ƒx** beside a field and choose **Use blocks** or **Write formula**. Enter percentages as decimals in a formula, such as `0.2` for 20%. Click **ƒx** again to collapse the editor. Expand **Script directive** to edit the entire line. The preview keeps the last valid result until you finish editing. Click **Locate issue** to return to the affected block and press Esc to restore the last valid input.
- In **Sample subtitle**, edit the text and duration or turn on **Karaoke**. Open **Preview parameters** to choose a style and try script parameters. Drag the slider to scrub or select a keyframe with a numeric progress value to jump to the same fraction of the whole preview. Stagger, repeats and ping-pong playback can put individual letters at different times.
- When you open the designer from the workbench, select clips in the timeline and switch the preview to **Selected clips**. Enable **Video** when available to see the background. The preview uses the project's existing styles, timing and effects without editing the project or moving the workbench playhead.

## Reuse blocks

Select a complete action, branch or segment and click **Wrap**. To include consecutive blocks at the same level, choose the last one under **Include through**. Enter a name, select the inputs to expose, set their names and defaults, then click **Save to library**. Choose an insertion point and click a block under **My blocks**, or drag it to a slot. Editing the contents affects only that occurrence.

## Share and use effects

Open **Resource Library → Import & Export → Export…** and select items under **Effect Scripts** and **Effect blocks**. Choose **Library package** to save them together in an `.aegilibrary` file. Packages with blocks use v7. After importing the package, the recipient can use the blocks under **My blocks** in the visual editor.

Choose **Individual files** to export scripts as `.aegieffect` and blocks as `.aegiblock`. Each block includes nested content and exposed inputs. Saving the script expands blocks into standard v3 statements. Reopening the source preserves the effect and its parameter values. Include the reusable block to share its group name and input controls.

Select a clip in the workbench, choose the saved card in **Effect presets** and click **Add effect**. Effects already on clips keep their own source and parameters when you edit the library script.

## Customize the canvas

Open **Settings → General → Effect designer canvas**. Choose the canvas background and grid color, toggle **Show grid**, enter a positive whole number for grid spacing in pixels and click **Apply**. These settings affect only the editing canvas.
