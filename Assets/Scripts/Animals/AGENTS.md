如果结构变化，需要更新AGENTS.md，但是确保内容精炼，不要加过多细节

# 动物 AI 实现约定

- 通用 `RunAwayAction` 会保持已选的绕行方向，前方连续 0.15 秒具备一个碰撞体直径的通行距离后恢复直行。当前绕行方向受阻时先试同侧偏转，再试另一侧。

- 以下脚本路径均相对于 `Scripts/Animals/`。
- `Behaviours/Species/`：物种专属的 `XxxBehaviour`，只实现该物种的差异逻辑。
- `Behaviours/Common/`：通用 Behaviour、可复用 Action 和 `XxxActionDefinition`；鸟类通用逻辑也放在这里。
- `Behaviours/Actions/`：独立的专用 Action 实现（如打斗、坡地逃跑）。
- `Behaviours/`：共享状态机、日常调度与行为基类；`Core/`：个体运行数据、移动、感知、生命及统一模拟；`Configuration/`：配置类型；`World/`：场景表现与声音。
- 新物种必须继承适用的通用 AI：鸟类优先继承鸟类通用 Behaviour（当前为树栖鸟类的 `TreeBirdBehaviour`）；其他动物直接继承 `GenericAnimalBehaviour`。不要直接继承 `AnimalBehaviourSet` 重写整套流程；可复用的类别逻辑提取到通用 Behaviour。
- 动作执行类继承 `AnimalAction`，负责执行与生命周期；动作配置类继承 `AnimalActionDefinition`（树栖鸟类用 `TreeBirdActionDefinition`），通过 `CreateRuntime()` 创建独立动作实例。
- 狼的嚎叫用 `HowlAction` 原地开始，通过日常动作配置控制时长和冷却。
- ScriptableObject 只保存共享配置；目标、计时器等运行状态保存在个体或动作实例中，不能写入共享资产。
- 物种配置资产放在 `Data/Animals/Behaviour/`，动作配置资产放在 `Data/Animals/Behaviour/SpeciesActions/`，通过 `AnimalSpeciesConfig.DailyBehaviours` 引用；权重、时长、冷却沿用现有日常调度。
- `AnimalSpeciesConfig` 的 World Audio 可配置行为进入时的单次音频，或每个个体按随机间隔从叫声列表选播一段。播放音量由物种音量和到玩家的距离共同决定，截止距离可填固定米数或当前视野半径的倍数。
- 复用 `AnimalAgent`、`AnimalSimulation` 及现有移动、感知、地形查询接口，不为新物种另建独立 Update/Tick 调度。
- 同时要在Animal Inspector的DebugUI中加上这个动物以及它相应的行为。

# AnimalInfo 结构

- `AnimalInfoLibrary` 是动物数据的统一入口；每个 `AnimalInfoEntry` 包含 `AnimalSpecies` 和 `photo`、`behaviour`、`info`、`spawnInfo` 四个引用，分别指向 `AnimalPhotoLibrary`、`AnimalSpeciesConfig`、`AnimalInfo`、`AnimalSpawnInfo`。
- 资产位于 `Assets/Data/Animals/`：父目录放 `AnimalInfoLibrary.asset`，`Photo/`、`Behaviour/`、`Info/`、`Spawn/` 分别存放对应资产；生成配置脚本位于 `Spawning/`。
- 游戏启动时由 List 建立 Dictionary，通过 `AnimalInfoLibrary.Active.BySpecies[species]` 获取条目；新增动物需在此注册完整引用。
- `AnimalInfoLibrary.TryChoosePhoto()` 委托普通辅助类 `AnimalPhotoSelector` 处理选图、裁剪和近期去重；`AnimalPhotoSubject` 的物种身份仍独立配置。
- `Animal Game/Animals/Info Photo Editor` 从 `AnimalInfoLibrary.asset` 载入物种，在 `AnimalInfo` 中保存 `Illustration` 的正方形裁剪框。中心以原图左下角为像素坐标原点；未配置时用居中最大正方形。
- `AnimalInfo.CatalogImageOffsetX/Y` 以界面像素为单位调整图鉴详情页的插图位置。

# AnimalUI 结构（Photos / Catalog）

- 界面代码位于 `AnimalPhoto/UI/`，其中 `Photos/` 和 `Catalog/` 分别组织照片界面与图鉴界面代码。
- 拍照立即自动保存；结果页 X 直接打开本次拍摄物种的 Catalog 详情、Y 打开本次拍摄物种的 Photos 分类，相册覆盖结果页，关闭后回到结果页。仅由照片结算页直接进入物种 Catalog 时，Species Recognition 按本次快照的 RecognitionBefore/After，用非缩放时间播放 1 秒 SmoothStep 增长，百分比文字随每根 1% 刻度逐级增加，慢帧也不跳过整数；Photos 相册等其他入口直接显示实际进度。切页/关闭取消旧动画。
- `AnimalArchiveUI` 统一管理输入、页面切换及打开界面时的游戏暂停；仅保留上一个界面，B 返回一次后再次按 B 关闭；页面包含 Photos、照片全屏查看、Catalog 和物种详情。
- `Photos/PhotoCollection` 管理照片筛选、排序和选择；`PhotosView` 渲染照片，`PhotosSidebarView` 复用 `CatalogSidebarView` 的六格列表、黄色选框与滚动动画；All Collection 置顶，其余按英文名称 A–Z 排序。Photos 顶部共用 Catalog 翻页栏样式，LT/RT 显示相邻集合并首尾循环；左摇杆和 D-pad 导航 Photo Index，右摇杆也可选择照片。
- 主 Catalog 使用 `MainCatalogView`（位于 `CatalogView.cs`）显示物种进度树及四列、两行可见网格，左摇杆 / D-pad 导航、A 进入详情；越界目标行移至顶部。物种详情保留 `CatalogSidebarView` 六格侧栏及 LT/RT 切换，RB 返回主 Catalog、Y 查看该物种照片；`CatalogView` 填充详情。拍到物种即解锁一级并在图鉴可见；网格显示 `Illustration` 的裁剪区域，三级圆标和百分比读取 `SpeciesProgress`。
- UXML、USS、Prefab 和 PanelSettings 位于 `Assets/Prefabs/Resources/UI/AnimalCatalog/`；自定义 VisualElement 负责网格、标题线、学名边框及照片尺寸等表现。
- Photos 和 Catalog 共用外框、标签栏、侧栏、内容边框及底栏尺寸；公共布局直接定义在共享样式中，不按页面切换尺寸。
- 背景网格由 `ArchiveGridElement` 复用照片结算页的 `PhotoResultGridElement`，统一为 56 像素间距、纯白、Alpha 3%；相册网格放在当前内容页的最底层，按内容边框裁切。
- 两页的 A/B/X/Y 和方向箭头为黑底白字、黄色圆环（42 像素直径、4 像素描边），LT/RT/LB/RB 保留白色矩形边框和黄色文字；`ArchiveButtonFeedback` 复用结算页的挤压回弹和涟漪，0.05 秒后执行操作、动画独立持续 0.2 秒，鼠标/键盘/手柄走同一入口，关闭时取消待执行动作。照片操作下划线与按键圆环底部对齐；长按删除按下仅缩放，删除成功后才播放涟漪。
- Photos 列表与大图页共用右侧信息区和翻页栏定位；左侧区域宽度等于页面内容高度，分别显示 Photo Index 或正方形大图，列表页不重复显示小预览图。
- 大图页切换照片时，`PhotosView` 保留上一张照片源图，0.32 秒内左右滑出/滑入；滑出照片随进度向移动方向的反侧后倾至 32°，左右镜像。`photo-frame` 裁切越界内容，动画使用非缩放时间，结束或关闭时释放旧图。
- 大图页与照片结算页共用 `PhotoIdleTilt`，7 秒循环转动；结算页两轴幅度为 4.5° / 3°，大图页倍率 1.5（6.75° / 4.5°）。右摇杆超过死区时手动控制，松开后平滑恢复自动转动，换图或重新进入时重置相位。
- Catalog 网格与物种侧栏只排列已解锁动物，不补空格，按英文显示名称 A–Z 排序；物种详情 LT/RT 在首尾循环。
- Catalog 物种页与 Photos 侧栏列表上下各有 LT Previous Species / RT Next Species，复用同一切换逻辑；LT 顶边位于原列表顶边，列表下移 42 像素，保持六格条目高度。
- Main Catalog 与 Photo Index 共用 `ArchiveColumnWave`：卡片按列以 4.8 秒周期、±4 像素浮动，各列错开相位；只改变视觉位移，离开页面或关闭时停止调度。
- 标签选中黄线位于内容背景上方，中心叠加与标签边框同色同宽的横线，避免跨越标签底边时被内容背景遮挡。
- Species 页的 `CatalogRulerElement` 按屏幕高度与统一的美洲野牛参考比例（1445:965）绘制所有物种标尺，不依赖是否配置插图；读取 `AnimalInfo.Height/TotalLength/BodyMass`。
- 详情插图使用物种的缩放、旋转和垂直偏移；正角度为顺时针，正偏移向下。
- Species 页详情使用普通容器；学名、Physical Characteristics 和 Distribution 顶部对齐，LT/RT 条贴齐页面右上角，其左端距动物名称 Label 右缘为屏幕宽度的 3%。
- Description 自然排在 Classification 与 Physical Characteristics 两栏下方；Distribution 等区块使用独立右栏。
- Distribution 共用一个右对齐的地图框；解锁后，已配置的地图替换默认底图。
- 图鉴识别度达到 1% 显示物种及其名称、插图，10% Classification、15% Habitat、20% Conservation Status、25% Lifespan、30% Distribution、40% Social Behavior、50% Diet、60% Activity Pattern、80% Description。进度动画到达门槛时同步解锁；Conservation Status 的黄色指针也在 20% 出现。
- 已保存照片来自 `SaveSystem.Current.photos`；`AnimalPhotoRecord` 保存原图标识、效果与裁剪参数，界面监听 `SaveSystem.Changed` 刷新；`PhotoDeleteHold` 管理长按 X 1.5 秒删除，`ArchiveHoldCircleElement` 显示环形进度，删除通过 `SaveSystem.DeletePhoto` 持久化。

- `SaveSystem` 统一读写 `Application.persistentDataPath/animal-save.bin`，缺失时创建空存档；`GameSave` 是普通数据类，二进制格式包含签名、版本、照片及物种进度，Editor 和独立 Player 使用同一逻辑。
- `StorePhoto` 拍照保存时立即增加认知度（所有镜头每张动物照片统一 5 点）。图鉴圆标仍按 1/30/100% 升级。仅首次拍到一个物种时，结算页 Catalog 后显示黄色星号，成功打开对应 Catalog 后清除。星号随文字打印，使用 Cargo 的 Orbitron-Medium 47 号字体，复用 InventoryController 的透明度闪烁（50%–100%，共用 MainUI 的周期配置），不缩放。Y/X/B 按下立即触发独立涟漪和按键快速缩小回弹，0.05 秒后执行对应页面操作，与解锁度无关。涟漪半径上限 108、快速淡出，位于照片上层、文字下层。存档 v3 迁移 v1/v2 时仅补计未上传照片，不重复计分。
- 结算快照记录保存前后的认知度，同一快照只保存一次；`PhotoResultRecognition` 按认知度百分比线性填充两条灰线之间的黄色圆弧长度，末端短刻度始终朝圆心。结算完全打开后用非缩放时间播放 1 秒 SmoothStep 增长，Photos/Catalog 覆盖时暂停，关闭时取消。

# Earthline 通信

- `AnimalPhoto/Communication/` 管理联系人、对话、方向键焦点与 4 列 × 3 行选照片窗口；L 开关，A 确认，Y 分享/全选，X 发送，B 返回。
- Prefab/UXML/USS 位于 `Assets/Prefabs/Resources/UI/Communication/`；`Assets/Data/Communication/Contacts.asset` 配置联系人枚举、职业和 Sprite 头像。
- `GameSave.conversations` 以节点 ID 和秒精度的游戏时间保存文字消息，当前节点从最后一条有效文字消息恢复；第 5 版存档迁移会移除旧版无节点 ID 的文字。第 13 版统一保存照片消息的时分秒和相册索引；读取旧档时保留 main 第 9 版已有的秒数，其他旧格式补 0。Earthline 界面显示到分钟。删除相册照片时同步移除和调整消息索引。
- Earthline 先显示联系人的预设历史，再显示存档消息。每个频道首次打开从顶部阅读，再次打开定位到最新消息；存档中的频道会话记录首次访问，包括只有预设历史的频道。无等待条件的连续 NPC 消息一次发完。Earthline 打开时玩法暂停，游戏时钟照常推进，每现实秒检查当前频道的待发消息和回复。计时从上一条文字消息（含预设历史）开始，单位为游戏秒。玩家回复按连线顺序取前三条玩家分支，再检查条件。照片分享不推进对话。
- 通讯窗口右上角的 Dates 按时间从早到晚列出当前联系人的消息日期和 Archive Gap。X 打开，上下选择，A 跳转，B 保留阅读位置，置顶的 Latest message 回到末尾。第 15 版存档记录新照片的发送日期，旧照片保留原顺序与时分秒。
- `SaveSystem.SharePhotos` 持久化消息、全局 sent 标记和已发送数量；上传不再增加认知度或解锁等级。
- WX-04、WX-05 上层原通讯机组打开本站日志，主动关闭日志后沿用原站点首次查看记录并停止该站广播。日志同步仍独立保存，WX-04 渡鸦过场仍在实际开始时单独记录。独立通讯终端仍可打开 Earthline。

# Contact Options

- `Animal Game/Communication/OptionEditor` 从 `Contacts.asset` 加载联系人，为缺失配置的联系人在 `Data/Communication/Options/` 创建同名资产。节点 ID 为列表索引加一，各节点按顺序保存出边的目标 ID 与条件。选中边后在 Inspector 编辑 `Duration`，格式为 `yyyy-MM-dd HH:mm:ss`，`0001-01-01 00:00:00` 表示零时长。旧 `children` 迁移为空条件的出边，交换删除时同步入口与连接引用。
- 每份 `ContactOptions` 独立保存普通入口、历史入口和按显示顺序排列的日期。历史沿第一个子节点前进，到达普通入口、没有子节点或即将重复访问时停止。缺少历史入口时不显示预设历史，缺少日期时使用游戏初始时间。发送者可以自由连接。
- 在 OptionEditor 的连线上选 `Insert Archive Gap` 可插入独立的档案缺失提示。缺失区间按节点保存起止日期，普通消息的历史日期和节点编号保持原顺序。游戏内在相应位置显示系统提示；插入某个可选回复分支的提示随该分支送达。
- History 的消息时间和 Archive Gap 的起止时间以分钟为单位。单独输入 `9:05` 沿用该字段原有的日期，也可直接填写日期或日期加时分。

- `AnimalTurnDeformation` ????? `bodyRenderer`????? Renderer ???

- 狼使用 WolfStrokeRig 和 Wolf Stroke Animation，在同一身体渲染器上绘制躯干与七道白色笔触。站立时各笔触错开节奏向外舒展、拉伸和回收，慢走时叠加步态。尾根带动尾尖延迟换向，奔跑时收窄摆幅。满速每秒 2.1 步，前肢向外划弧再内收，最大前伸领先后腰 67.2 个原图像素，落定约 0.113 秒后，后腰用约 0.09 秒追上。源精灵修改后，用配置 Inspector 的 Bake Stroke Weights 刷新权重、分层贴图和笔触重心。拍照与扫描共用当前姿态的边界。
- 其他八个物种共用 Wolf Stroke Animation，每张贴图使用独立的笔触权重，幼体沿用对应物种权重和原有尺寸。转向时笔触从头到尾错时移动，整张贴图按躯干和尾巴的延迟朝向连续弯曲。只有狼开启分层步态烘焙。
- 叉角羚和美洲野牛奔跑时以身体中点为轴纵向伸缩，两侧笔触开合，后方笔触略延迟。每种动物的成年和幼体共用笔触配置。满速时叉角羚每秒循环 2.1 次，美洲野牛每秒 1.4 次。
- 啄木鸟根据 `TreeBirdBehaviour.IsInFlight` 切换展翅贴图。飞行动作在首条路径成功后展开，航点衔接时保持展开，落地或退出飞行动作时收翅。同树活动沿用收翅贴图。两种形态共用身体渲染器和材质，各自使用烘焙的笔触权重。展翅贴图使用 mipmap 和三线性过滤。
- 狼急转时，躯干和各笔触共用从颈部推向髋部的弧形变形。转向按原图的头尾顺序展开，曲率根据当前笔触的宽度限制。

- 植物交互统一在根节点的 `Vegetation : WorldInteraction`；动物视线使用 `SightBlocking` 标记的线段四叉树查询，不维护植物遮挡列表。

- `TiledLevelAsset` 引用由二进制 `.spawnregions` 导入的 `AnimalSpawnRegionsAsset`。在 Animal Spawn Regions 窗口增删动物、选择物种和编辑多边形，点击 Save 写盘。已知物种各保留一项，`Unknown` 条目不参与生成。
- `AnimalSpawnInfo.AllowedTerrains` 使用地表 Palette 的 `TerrainKind`，`IsAquatic` 标记水生。Animal Spawn Regions 使用当前 Tiled Level 的 TerrainRegions 裁剪多边形并保留内洞。水生只与从 Water Mask 烘焙的 Water 区域求交。

- `AnimalSpawner` starts a natural spawn check every 9 gameplay seconds after the initial check. It skips distant polygons, spreads species checks and spawn attempts across frames, and triangulates land regions only after a successful spawn roll. It samples within 2R–5R using the initial view radius R in meters and rechecks the current player distance before spawning. Vegetation binding and altitude bounds come from `AnimalSpawnInfo`. The global active-agent registry supplies the spawn limit, and initialized animals beyond 5R despawn in every state.
- `AnimalSpawnInfo.IsSocial` makes a species' first successful roll per check attempt three nearby animals, with later successes adding one. The first batch may cross the global cap. Successful members share an `AnimalGroup` ticked by `AnimalSimulation`, with a random leader selected at the end of the check.
- Animals initialize and spawn on ready terrain tiles while neighboring height data loads.
- `AnimalIndoorArea` uses room footprints on always-active building roots. Spawn candidates, destinations, and body sweeps share the indoor rule, including flight and passive displacement.
