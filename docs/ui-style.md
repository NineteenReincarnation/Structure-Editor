# Structure Editor — lilt reference visual specification

## Source and target

- Original: https://github.com/chhongzh/lilt (MIT).
- The original lilt default `ui.CurrentTheme` is monochrome black/white
  (`gfx.Black` and `gfx.White`), with an inverted focus cursor when the
  display driver supports inversion.
- For this project the user-provided PNG/GIF is the **visual reference**:
  dominant background `#080A0E`, dominant foreground / inverse fill
  `#C8E6FF`, low-relief outer surface `#0D1117`.
- Color tokens come exclusively from `src/StructureEditor/UI/Theme/MP_StudioTheme.cs`.
  Do not reintroduce a custom blue-grey gradient palette.

## Uniform surfaces

- Window, menu, toolbar, navigator, side panels and CP footer: `#080A0E`.
- Canvas and inset preview well: `#0D1117`, to preserve sprite contrast.
- Text, interactive outlines and selected row backgrounds: `#C8E6FF`.
- Selected text: `#080A0E`; secondary metadata gets one dim foreground.
- Borders are crisp 1px lines, radius 0 or at most one pixel where appropriate.
  No glossy gradients, multi-color shadows, neon cyan glow or tinted glass.
- Hover uses translucent foreground, never a new saturated background.
- Selected fill belongs to the selected item. The spring cursor is an
  independent, transparent travelling outline and cannot mask other rows.

## Typography and motion

- Unifont is preferred for all labels, including Chinese where glyphs exist.
  Users can install it or place `unifont.otf` in `app/Fonts/`.
- Use `MP_LiltTheme` for WPF/WinForms font selection and pixel snap.
- Preserve lilt-style lead/trail springs, press/release feedback and inertial
  scrolling, but never let motion obscure neighboring rows.
- Buttons follow lilt's outline/fill-inversion model. Avoid a native beveled
  button look, especially on the inspector.
- At 96 DPI keep 40px header bands and consistent 10px panel insets.
- Text must remain readable at common 125%, 150% and 200% Windows scaling.

## UI checks

- Build the main editor and run Windows startup smoke checks.
- Confirm the theme token contract and selected-row contrast.
- Inspect normal and narrow windows: no tab obstruction, labels clamped,
  no scrollbar overlap, focus visible and no native white control areas.
- Only a real Windows UI screenshot validates the *rendered* look; CI
  compilation alone is not pixel-level visual acceptance.

## 键盘与按键反馈

以下快捷键是现有交互约束；修改导航前须更新相关回归测试。

| 位置 | 快捷键与行为 |
| --- | --- |
| 工作区域 | `F6` / `Shift+F6` 前后切换 |
| 文档标签、素材／结构／CP 页签 | `A/D` 或方向键左右 **立即切换内容**；`Enter` 进入下一区域 |
| 素材与结构列表 | `W/S` 上下选择；第一项按 `W` 可进入上方筛选区。结构单击或按 `Enter` 打开，右键菜单可复制关联 XML 的路径 |
| 地板、屋顶与墙 | 选中素材后打开「笔刷」。拖动可画实心或空心矩形、圆、椭圆、菱形和直角三角，也能画直线和棋盘格。单格墙使用同一组笔刷，红色预览格表示已有其他对象并会跳过。铅笔和直线可选方形／圆形笔尖，区域填充可点封闭空白区，地板和屋顶也可替换连通的同材质区域 |
| 镜像与中心绘制 | 「笔刷 → 实时镜像」可选左右、上下或四向。首次启用时轴按结构居中，可从同一菜单在画布指定格中心或格线作为新轴心。镜像适用于放置、成组粘贴、擦除和删除。炮塔等有朝向的建筑会翻转朝向，重叠冲突时取消整组建筑放置。按住 `Ctrl` 拖动形状，以按下鼠标的格子为中心向外扩大 |
| 筛选下拉框 | `Tab` 展开／收起，`W/S` 选择，`Enter` 确认 |
| 画布 | `A` 跳到左侧列表，`W` 跳到工具栏，`Tab` 切换图层 |
| 炮塔射程 | `Ctrl+K` 或「视图 → 射击范围」显示炮塔主武器的射程。内侧点线圈表示最小射程，范围按武器定义显示 |
| 搜索和快速定位 | `Ctrl+F` 搜索；`Ctrl+L` 图层；`Alt+1/2/3` 切换左侧页签 |
| 同类对象全选 | `Alt+左键` 按当前文档内的 `Kind + DefName` 选中所有同类对象 |

搜索输入框必须保留文字输入；焦点高亮不能与实际选中页签分离。
声音统一通过 `MP_UiSound` 播放，`MP_GamepadSoundDesign` 负责短促、适中清晰度的手柄按键采样；缺失输出设备时静音，不妨碍命令。使用 NAudio（MIT）混音，不分发外部音频采样。
