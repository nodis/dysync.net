<template>
  <div class="library-page">
    <div class="library-head">
      <div>
        <h2>视频库管理</h2>
        <p>先看清单，确认后再动文件与记录；每一步都会写操作日志，删除只进回收站，可恢复。</p>
      </div>
      <a-button :loading="loadingOverview" @click="loadOverview">刷新概览</a-button>
    </div>

    <div class="stat-row">
      <div class="stat-card"><span>作品记录</span><b>{{ overview.videoCount ?? '-' }}</b></div>
      <div class="stat-card"><span>作者数</span><b>{{ overview.authorCount ?? '-' }}</b></div>
      <div class="stat-card warn"><span>文件缺失</span><b>{{ overview.missingCount ?? '-' }}</b></div>
      <div class="stat-card"><span>待确认改名</span><b>{{ overview.renameCandidateCount ?? '-' }}</b></div>
      <div class="stat-card"><span>记录占用</span><b>{{ formatSize(overview.totalSize) }}</b></div>
    </div>

    <div v-if="runningTaskList.length" class="task-bar">
      <div v-for="task in runningTaskList" :key="task.id" class="task-line">
        <a-tag :color="task.status === 'running' ? 'processing' : task.status === 'done' ? 'green' : 'red'">
          {{ task.status === 'running' ? '运行中' : task.status === 'done' ? '已完成' : '失败' }}
        </a-tag>
        <span class="task-title">{{ task.title }}</span>
        <span v-if="task.total > 0" class="task-progress">{{ task.done }} / {{ task.total }}</span>
        <span class="task-msg">{{ task.message }}</span>
      </div>
    </div>

    <a-tabs v-model:activeKey="activeTab">
      <a-tab-pane key="authors" tab="作者改名">
        <a-alert type="info" show-icon message="作者归属只认作者 ID（抖音 uid），昵称只是显示。下面是同一作者 ID 下出现过多个昵称的记录，统一后会回写作品记录与关注列表，并可按新名字整理目录。" />
        <a-table
          class="library-table"
          :columns="renameColumns"
          :data-source="renameRows"
          :loading="loadingRenames"
          :pagination="{ pageSize: 10 }"
          row-key="authorId"
          size="small"
        >
          <template #bodyCell="{ column, record }">
            <template v-if="column.key === 'previousNames'">
              {{ (record.previousNames || []).join('、') || '无' }}
            </template>
            <template v-else-if="column.key === 'lastSyncTime'">
              {{ formatTime(record.lastSyncTime) }}
            </template>
            <template v-else-if="column.key === 'action'">
              <a-popconfirm
                :title="'把所有作品统一为「' + record.currentName + '」，并把该作者目录改成新名字？'"
                ok-text="确认"
                cancel-text="取消"
                @confirm="applyAuthorRename(record)"
              >
                <a-button type="primary" size="small" :loading="applyingAuthor === record.authorId">
                  统一并改目录
                </a-button>
              </a-popconfirm>
            </template>
          </template>
        </a-table>
      </a-tab-pane>

      <a-tab-pane key="structure" tab="存储结构整理">
        <a-alert type="info" show-icon message="仅整理收藏、喜欢、关注三类；合集、短剧、自定义收藏夹与自定义作者目录不自动迁移。整理过程会暂停其它库操作，建议先停掉同步任务。" />
        <div class="form-row">
          <span class="form-label">整理方式</span>
          <a-radio-group v-model:value="planForm.mode">
            <a-radio value="author">按作者建子目录</a-radio>
            <a-radio value="month">按发布年月建子目录</a-radio>
            <a-radio value="flat">全部平铺到根目录</a-radio>
          </a-radio-group>
          <span class="form-tip">启用统一下载根后，这里的整理目标也会指向统一根（{{ settings.unifiedRootPath || '/app/all' }}）</span>
        </div>
        <div class="form-row">
          <span class="form-label">文件名模板</span>
          <a-input
            v-model:value="planForm.fileNameTemplate"
            allow-clear
            placeholder="留空表示不改文件名，例如：{author}-{title}-{resolution}"
            style="max-width: 520px"
          />
          <span class="form-tip">变量：{author} {remark} {title} {id} {date} {year} {month} {resolution}</span>
        </div>
        <div class="form-row">
          <a-space>
            <a-button :loading="planning" @click="loadPlan">生成预览</a-button>
            <a-popconfirm
              :title="'确认执行这 ' + (plan?.readyCount || 0) + ' 条调整？将真实移动目录、重命名文件并更新数据库。'"
              ok-text="执行"
              cancel-text="取消"
              :disabled="!plan || plan.readyCount === 0"
              @confirm="applyPlan"
            >
              <a-button type="primary" :disabled="!plan || plan.readyCount === 0" :loading="applying">
                执行调整（{{ plan?.readyCount || 0 }}）
              </a-button>
            </a-popconfirm>
            <a-input
              v-model:value="rollbackBatchId"
              placeholder="填入批次号可回滚"
              allow-clear
              style="width: 240px"
            />
            <a-button :disabled="!rollbackBatchId" :loading="rollingBack" @click="rollback">回滚该批次</a-button>
          </a-space>
        </div>

        <div v-if="plan" class="plan-summary">
          共 {{ plan.total }} 条：可执行 {{ plan.readyCount }}，无需调整 {{ plan.unchangedCount }}，跳过 {{ plan.skipCount }}
          <span v-if="lastBatchId" class="batch-tip">上次执行批次：{{ lastBatchId }}</span>
        </div>

        <a-table
          class="library-table"
          :columns="planColumns"
          :data-source="plan?.items || []"
          :pagination="{ pageSize: 20 }"
          row-key="videoId"
          size="small"
        >
          <template #bodyCell="{ column, record }">
            <template v-if="column.key === 'status'">
              <a-tag :color="record.status === 'ready' ? 'blue' : record.status === 'skip' ? 'orange' : 'default'">
                {{ statusText[record.status] || record.status }}
              </a-tag>
            </template>
          </template>
        </a-table>
      </a-tab-pane>

      <a-tab-pane key="duplicates" tab="重复清理">
        <a-alert
          type="warning"
          show-icon
          message="清理不会物理删除：作品目录移到回收站（.library_recycle/批次号，带 .nomedia 避免被刮削），同时删除记录并登记抑制，避免下次同步重新下载。目录被多个作品共用或与保留项同目录的行会自动跳过。"
        />
        <div class="form-row">
          <a-space>
            <a-button type="primary" :loading="scanning" @click="scanDuplicates">扫描重复</a-button>
            <a-checkbox v-model:checked="scanDeep">包含画面相似判定（较慢，依赖 ffmpeg）</a-checkbox>
            <a-button
              danger
              :disabled="!duplicateGroups.length"
              :loading="cleaning"
              @click="confirmCleanAll"
            >
              清理全部组的非保留项
            </a-button>
            <span v-if="duplicateScan" class="form-tip">
              扫描 {{ duplicateScan.scannedVideos }} 条，哈希计算 {{ duplicateScan.hashedVideos }} 条，缺失 {{ duplicateScan.missingVideos }} 条，
              重复 {{ duplicateScan.groupCount }} 组，可释放约 {{ formatSize(duplicateScan.reclaimableBytes) }}
            </span>
          </a-space>
        </div>
        <a-alert v-if="duplicateScan?.warning" type="warning" show-icon :message="duplicateScan.warning" />

        <div v-for="group in duplicateGroups" :key="group.key" class="dup-group">
          <div class="dup-head">
            <a-tag :color="group.level === 'aweme_id' ? 'blue' : group.level === 'sha256' ? 'purple' : 'cyan'">{{ levelText[group.level] || group.level }}</a-tag>
            <span class="dup-reason">{{ group.reason }}</span>
          </div>
          <div class="dup-items">
            <label v-for="it in group.items" :key="it.videoId" class="dup-item">
              <input
                type="radio"
                :name="group.key"
                :checked="keepSelections[group.key] === it.videoId"
                @change="keepSelections[group.key] = it.videoId"
              />
              <span class="dup-title">{{ it.title || it.awemeId }}</span>
              <span class="dup-meta">{{ it.author }} · {{ it.type }} · {{ it.resolution || '未知分辨率' }} · {{ formatSize(it.fileSize) }}</span>
              <span class="dup-detail">{{ it.detail || '' }}</span>
              <span class="dup-path">{{ it.folder }}</span>
              <span v-if="it.missing" class="dup-missing">文件缺失</span>
              <span v-if="keepSelections[group.key] === it.videoId" class="dup-keep">保留</span>
            </label>
          </div>
        </div>
        <a-empty v-if="duplicateScan && !duplicateGroups.length" description="未发现重复" />
      </a-tab-pane>

      <a-tab-pane key="settings" tab="下载设置">
        <a-alert
          type="info"
          show-icon
          message="统一下载根开启后，收藏、喜欢、关注三类新下载的视频都按所选结构落到同一个根目录（默认 /app/all），请在 docker compose 里把宿主目录映射到该路径并保证可写；合集、短剧、自定义收藏夹仍按各自目录。"
        />
        <div class="form-row">
          <span class="form-label">统一根</span>
          <a-switch v-model:checked="settingsForm.unifiedRootEnabled" checked-children="开" un-checked-children="关" />
          <span class="form-tip">关闭时按账号配置里的收藏、喜欢、关注目录分别存放</span>
        </div>
        <div class="form-row">
          <span class="form-label">统一根路径</span>
          <a-input v-model:value="settingsForm.unifiedRootPath" placeholder="/app/all" style="max-width: 360px" />
          <a-tag v-if="settingStatus" :color="settingStatus.exists && settingStatus.writable ? 'green' : 'red'">
            {{ settingStatus.exists ? (settingStatus.writable ? '目录存在且可写' : '目录不可写') : '目录不存在' }}
          </a-tag>
          <span v-if="settingStatus?.message && !(settingStatus.exists && settingStatus.writable)" class="form-tip warn-text">{{ settingStatus.message }}</span>
        </div>
        <div class="form-row">
          <span class="form-label">目录结构</span>
          <a-radio-group v-model:value="settingsForm.layout">
            <a-radio value="author">按作者建子目录</a-radio>
            <a-radio value="month">按发布年月建子目录</a-radio>
            <a-radio value="flat">全部平铺在统一根下</a-radio>
          </a-radio-group>
          <span class="form-tip">每条视频仍保留独立文件夹，封面、NFO 等配套文件随文件夹一起存放</span>
        </div>
        <div class="form-row">
          <span class="form-label">作者自定义文件夹</span>
          <a-radio-group v-model:value="settingsForm.savePathPriority">
            <a-radio value="root">统一根优先（推荐）</a-radio>
            <a-radio value="custom">自定义文件夹优先</a-radio>
          </a-radio-group>
          <a-tooltip title="关注列表或下载记录里手填过保存文件夹的作者。统一根优先：这些作者也进统一根，手填的文件夹名仍作为子目录名；自定义文件夹优先：这些作者不进统一根，仍下载到原来源根的自定义文件夹里。">
            <span class="form-tip">说明：关于手填过保存文件夹的作者如何处理（鼠标停留查看）</span>
          </a-tooltip>
        </div>
        <div class="form-row">
          <span class="form-label">备注名命名</span>
          <a-switch v-model:checked="settingsForm.preferRemarkForNaming" checked-children="优先" un-checked-children="不用" />
          <span class="form-tip">开启后新下载的作者目录优先用关注列表里填写的备注名；文件名模板可用 {remark} 变量</span>
        </div>
        <div class="form-row">
          <span class="form-label">回收站目录</span>
          <a-input v-model:value="settingsForm.recyclePath" placeholder="留空自动：统一根下 .library_recycle，未启用统一根时放各来源根下" style="max-width: 520px" allow-clear />
        </div>
        <div class="form-row">
          <a-space>
            <a-button type="primary" :loading="savingSetting" @click="saveSettings">保存设置</a-button>
            <a-popconfirm
              title="按当前设置把收藏、喜欢、关注的历史文件整理到统一根？任务在后台慢慢跑，期间建议停掉同步。"
              ok-text="开始迁移"
              cancel-text="取消"
              :disabled="!settings.unifiedRootEnabled || !settingStatus?.writable"
              @confirm="startMigrate"
            >
              <a-button :disabled="!settings.unifiedRootEnabled || !settingStatus?.writable" :loading="runningTaskList.some((t) => t.type === 'migrate' && t.status === 'running')">
                迁移历史文件到统一根
              </a-button>
            </a-popconfirm>
            <span class="form-tip">迁移按批次写日志，单条失败不影响其它条目；过程中日志里会输出进度</span>
          </a-space>
        </div>
        <a-alert v-if="settings.unifiedRootEnabled" type="warning" show-icon message="启用统一根后请确认已在 docker compose 中把宿主目录映射到统一根路径（例如 - /vol1/1000/Douyinsync/all:/app/all），目录不存在或不可写时同步会报错并跳过，不会写到别处。" />
      </a-tab-pane>

      <a-tab-pane key="missing" tab="缺失文件">
        <a-alert
          type="warning"
          show-icon
          message="缺失记录指数据库里有、磁盘上找不到视频文件的记录。清理只删除记录并写抑制（避免重新下载），不移动任何文件；已清理的记录可在回收站里等文件恢复后一键匹配恢复。"
        />
        <div class="form-row">
          <a-space>
            <a-button :loading="scanningMissing" @click="scanMissing">扫描缺失记录</a-button>
            <a-button
              danger
              :disabled="!missingScan || missingScan.missingCount === 0 || missingScan.blocked"
              :loading="runningTaskList.some((t) => t.type === 'clean_missing' && t.status === 'running')"
              @click="confirmCleanMissing"
            >
              清理缺失记录（{{ missingScan?.missingCount || 0 }}）
            </a-button>
            <a-checkbox v-model:checked="missingScanIncludeRestored" @change="scanMissing">同时查看已恢复的</a-checkbox>
          </a-space>
        </div>
        <a-alert v-if="missingScan?.blocked" type="error" show-icon :message="missingScan.blockReason" />
        <div v-if="missingScan && !missingScan.blocked && missingScan.missingCount > 0" class="plan-summary">
          共 {{ missingScan.totalVideos }} 条记录，缺失 {{ missingScan.missingCount }} 条（{{ Math.round((missingScan.ratio || 0) * 100) }}%），其中无保存路径 {{ missingScan.blankPathCount }} 条
        </div>
        <div v-if="missingScan?.rootStates?.length" class="root-states">
          <a-tag v-for="r in missingScan.rootStates" :key="r.root" :color="r.exists && r.hasEntries ? 'green' : 'red'">
            {{ r.type }}：{{ r.root }} · {{ r.exists ? (r.hasEntries ? (r.writable ? '可用' : '不可写') : '空目录') : '不存在' }}
          </a-tag>
        </div>
        <a-table
          class="library-table"
          :columns="missingColumns"
          :data-source="missingScan?.items || []"
          :pagination="{ pageSize: 10 }"
          row-key="videoId"
          size="small"
        >
          <template #bodyCell="{ column, record }">
            <template v-if="column.key === 'createTime'">{{ formatTime(record.createTime) }}</template>
            <template v-else-if="column.key === 'fileSize'">{{ formatSize(record.fileSize) }}</template>
            <template v-else-if="column.key === 'folder'">
              <span class="dup-path">{{ record.folder || '（空）' }}</span>
            </template>
          </template>
        </a-table>
      </a-tab-pane>

      <a-tab-pane key="batch" tab="批量管理">
        <a-alert
          type="info"
          show-icon
          message="按条件筛选作品，勾选后批量删除到回收站（移动目录 + 删除记录 + 写抑制 + 留快照，可恢复）。"
        />
        <div class="form-row">
          <a-input v-model:value="batchFilters.keyword" placeholder="标题 / 作者 / 作品 ID 关键词" allow-clear style="width: 220px" />
          <a-select v-model:value="batchFilters.type" style="width: 140px">
            <a-select-option value="">全部来源</a-select-option>
            <a-select-option value="dy_collects">收藏</a-select-option>
            <a-select-option value="dy_favorite">喜欢</a-select-option>
            <a-select-option value="dy_follows">关注</a-select-option>
          </a-select>
          <a-input v-model:value="batchFilters.dateFrom" placeholder="发布起 YYYY-MM-DD" allow-clear style="width: 160px" />
          <a-input v-model:value="batchFilters.dateTo" placeholder="发布止 YYYY-MM-DD" allow-clear style="width: 160px" />
          <a-checkbox v-model:checked="batchFilters.onlyMissing">只看文件缺失</a-checkbox>
          <a-button :loading="querying" @click="queryVideos(1)">查询</a-button>
          <a-popconfirm
            :title="'确认删除选中的 ' + batchSelection.length + ' 条作品？目录会移到回收站，可恢复。'"
            ok-text="删除"
            cancel-text="取消"
            :disabled="!batchSelection.length"
            @confirm="batchDelete"
          >
            <a-button danger :disabled="!batchSelection.length" :loading="runningTaskList.some((t) => t.type === 'batch_delete' && t.status === 'running')">
              删除选中（{{ batchSelection.length }}）
            </a-button>
          </a-popconfirm>
        </div>
        <a-table
          class="library-table"
          :columns="videoColumns"
          :data-source="videoPage.items || []"
          :loading="querying"
          row-key="videoId"
          size="small"
          :row-selection="{ selectedRowKeys: batchSelection, onChange: batchSelectChange }"
          :pagination="videoPagination"
          @change="onVideoTableChange"
        >
          <template #bodyCell="{ column, record }">
            <template v-if="column.key === 'createTime'">{{ formatTime(record.createTime) }}</template>
            <template v-else-if="column.key === 'fileSize'">{{ formatSize(record.fileSize) }}</template>
            <template v-else-if="column.key === 'missing'">
              <a-tag :color="record.missing ? 'red' : 'green'">{{ record.missing ? '缺失' : '正常' }}</a-tag>
            </template>
          </template>
        </a-table>
      </a-tab-pane>

      <a-tab-pane key="recycle" tab="回收站">
        <a-alert
          type="warning"
          show-icon
          message="回收站位于 .library_recycle（点开头并带 .nomedia，Emby/Jellyfin 不会扫描）。恢复会把目录搬回原位、按快照补回记录并解除抑制；如果挂载盘恢复后文件已重新出现，可以点“一键匹配恢复”。"
        />
        <div class="form-row">
          <a-space>
            <a-button :loading="loadingRecycle" @click="loadRecycle">刷新回收站</a-button>
            <a-button type="primary" :loading="autoMatching" @click="autoMatchRestore">一键匹配恢复</a-button>
            <a-checkbox v-model:checked="recycleIncludeRestored" @change="loadRecycle">显示已恢复</a-checkbox>
            <a-select v-model:value="recycleBatch" style="width: 240px" allow-clear placeholder="按批次筛选" @change="loadRecycle">
              <a-select-option v-for="b in recycle?.batches || []" :key="b.batchId" :value="b.batchId">
                {{ formatTime(b.createdAt) }} · {{ reasonText[b.reason] || b.reason }} · {{ b.count }} 条（已恢复 {{ b.restoredCount }}）
              </a-select-option>
            </a-select>
          </a-space>
        </div>
        <div class="form-row" v-if="recycle?.items?.length">
          <a-popconfirm
            :title="'确认恢复当前列表里所有可恢复的条目？'"
            ok-text="恢复"
            cancel-text="取消"
            @confirm="restoreAllInList"
          >
            <a-button>恢复当前列表全部（{{ restorableItems.length }}）</a-button>
          </a-popconfirm>
        </div>
        <a-table
          class="library-table"
          :columns="recycleColumns"
          :data-source="recycle?.items || []"
          :loading="loadingRecycle"
          :pagination="{ pageSize: 10 }"
          row-key="id"
          size="small"
        >
          <template #bodyCell="{ column, record }">
            <template v-if="column.key === 'reason'">{{ reasonText[record.reason] || record.reason }}</template>
            <template v-else-if="column.key === 'createdAt'">{{ formatTime(record.createdAt) }}</template>
            <template v-else-if="column.key === 'status'">
              <a-tag :color="record.restored ? 'default' : record.restorable ? 'green' : 'orange'">{{ record.statusText }}</a-tag>
            </template>
            <template v-else-if="column.key === 'action'">
              <a-button v-if="!record.restored" size="small" :disabled="!record.restorable" @click="restoreOne(record)">恢复</a-button>
            </template>
          </template>
        </a-table>
      </a-tab-pane>
    </a-tabs>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { message, Modal } from 'ant-design-vue';
import http from '@/store/http';

const activeTab = ref('authors');
const loadingOverview = ref(false);
const overview = reactive<any>({});
const runningTasks = reactive<Record<string, any>>({});
const taskTimers: Record<string, any> = {};

const runningTaskList = computed(() => Object.values(runningTasks));

const loadingRenames = ref(false);
const renameRows = ref<any[]>([]);
const applyingAuthor = ref('');
const renameColumns = [
  { title: '作者 ID', dataIndex: 'authorId', key: 'authorId', width: 220 },
  { title: '当前名', dataIndex: 'currentName', key: 'currentName', width: 160 },
  { title: '曾用名', key: 'previousNames', width: 220 },
  { title: '作品数', dataIndex: 'videoCount', key: 'videoCount', width: 90 },
  { title: '最近同步', key: 'lastSyncTime', width: 170 },
  { title: '操作', key: 'action', width: 150 },
];

const planForm = reactive({ mode: 'author', fileNameTemplate: '' });
const planning = ref(false);
const applying = ref(false);
const plan = ref<any>(null);
const lastBatchId = ref('');
const rollbackBatchId = ref('');
const rollingBack = ref(false);
const planColumns = [
  { title: '标题', dataIndex: 'title', key: 'title', ellipsis: true, width: 220 },
  { title: '作者', dataIndex: 'author', key: 'author', width: 130 },
  { title: '旧目录', dataIndex: 'oldFolder', key: 'oldFolder', ellipsis: true, width: 240 },
  { title: '新目录', dataIndex: 'newFolder', key: 'newFolder', ellipsis: true, width: 240 },
  { title: '状态', dataIndex: 'status', key: 'status', width: 90 },
  { title: '原因', dataIndex: 'reason', key: 'reason', ellipsis: true, width: 160 },
];
const statusText: Record<string, string> = { ready: '可执行', unchanged: '无需调整', skip: '跳过' };
const levelText: Record<string, string> = { aweme_id: '同作品 ID', sha256: '同文件内容', perceptual: '画面相似' };

const scanning = ref(false);
const cleaning = ref(false);
const scanDeep = ref(true);
const duplicateScan = ref<any>(null);
const duplicateGroups = ref<any[]>([]);
const keepSelections = reactive<Record<string, string>>({});

const settings = reactive<any>({ unifiedRootEnabled: false, unifiedRootPath: '/app/all', layout: 'author', savePathPriority: 'root', preferRemarkForNaming: false, recycleBasePath: '' });
const settingsForm = reactive<any>({ unifiedRootEnabled: false, unifiedRootPath: '/app/all', layout: 'author', savePathPriority: 'root', preferRemarkForNaming: false, recyclePath: '' });
const settingStatus = ref<any>(null);
const savingSetting = ref(false);

const scanningMissing = ref(false);
const missingScan = ref<any>(null);
const missingScanIncludeRestored = ref(false);
const missingColumns = [
  { title: '标题', dataIndex: 'title', key: 'title', ellipsis: true, width: 220 },
  { title: '作者', dataIndex: 'author', key: 'author', width: 130 },
  { title: '来源', dataIndex: 'type', key: 'type', width: 110 },
  { title: '发布', key: 'createTime', width: 150 },
  { title: '大小', key: 'fileSize', width: 90 },
  { title: '原目录', key: 'folder', ellipsis: true },
];

const batchFilters = reactive({ keyword: '', type: '', dateFrom: '', dateTo: '', onlyMissing: false, pageIndex: 1, pageSize: 20 });
const querying = ref(false);
const videoPage = reactive<any>({ total: 0, items: [] });
const batchSelection = ref<string[]>([]);
const videoColumns = [
  { title: '标题', dataIndex: 'title', key: 'title', ellipsis: true, width: 220 },
  { title: '作者', dataIndex: 'author', key: 'author', width: 120 },
  { title: '来源', dataIndex: 'type', key: 'type', width: 100 },
  { title: '分辨率', dataIndex: 'resolution', key: 'resolution', width: 90 },
  { title: '发布', key: 'createTime', width: 150 },
  { title: '大小', key: 'fileSize', width: 90 },
  { title: '状态', key: 'missing', width: 80 },
];
const videoPagination = computed(() => ({
  current: batchFilters.pageIndex,
  pageSize: batchFilters.pageSize,
  total: videoPage.total || 0,
  showSizeChanger: true,
  showTotal: (total: number) => `共 ${total} 条`,
}));

const recycle = ref<any>(null);
const recycleBatch = ref<string | undefined>(undefined);
const recycleIncludeRestored = ref(false);
const loadingRecycle = ref(false);
const autoMatching = ref(false);
const reasonText: Record<string, string> = { duplicate: '重复清理', missing: '缺失清理', batch_delete: '批量删除' };
const recycleColumns = [
  { title: '标题', dataIndex: 'title', key: 'title', ellipsis: true, width: 200 },
  { title: '作者', dataIndex: 'author', key: 'author', width: 110 },
  { title: '原因', key: 'reason', width: 100 },
  { title: '原目录', dataIndex: 'oldFolder', key: 'oldFolder', ellipsis: true },
  { title: '清理时间', key: 'createdAt', width: 150 },
  { title: '状态', key: 'status', width: 100 },
  { title: '操作', key: 'action', width: 80 },
];
const restorableItems = computed(() => (recycle.value?.items || []).filter((x: any) => x.restorable && !x.restored));

function formatSize(bytes?: number) {
  if (!bytes) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let value = bytes;
  let index = 0;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index++;
  }
  return value.toFixed(index === 0 ? 0 : 1) + ' ' + units[index];
}

function formatTime(value?: string) {
  if (!value) return '—';
  return String(value).replace('T', ' ').slice(0, 19);
}

async function loadOverview() {
  loadingOverview.value = true;
  try {
    const res: any = await http.request<string, any>('/api/library/overview', 'get');
    Object.assign(overview, res.data || {});
  } catch (err: any) {
    message.error(err?.message || '加载概览失败');
  } finally {
    loadingOverview.value = false;
  }
}

async function loadRenames() {
  loadingRenames.value = true;
  try {
    const res: any = await http.request<string, any>('/api/library/author-renames', 'get');
    renameRows.value = res.data || [];
  } catch (err: any) {
    message.error(err?.message || '加载改名列表失败');
  } finally {
    loadingRenames.value = false;
  }
}

async function applyAuthorRename(record: any) {
  applyingAuthor.value = record.authorId;
  try {
    const res: any = await http.request<string, any>('/api/library/author-renames/apply', 'post_json', {
      authorId: record.authorId,
      newName: record.currentName,
    });
    const data = res.data || {};
    message.success(`已更新 ${data.updatedVideos || 0} 条记录，迁移 ${data.movedFolders || 0} 个目录`);
    await Promise.all([loadRenames(), loadOverview()]);
  } catch (err: any) {
    message.error(err?.message || '应用改名失败');
  } finally {
    applyingAuthor.value = '';
  }
}

async function loadPlan() {
  planning.value = true;
  try {
    const res: any = await http.request<string, any>('/api/library/plan', 'post_json', {
      mode: planForm.mode,
      fileNameTemplate: planForm.fileNameTemplate,
    });
    plan.value = res.data || null;
  } catch (err: any) {
    message.error(err?.message || '生成预览失败');
  } finally {
    planning.value = false;
  }
}

async function applyPlan() {
  applying.value = true;
  try {
    const res: any = await http.request<string, any>('/api/library/apply', 'post_json', {
      mode: planForm.mode,
      fileNameTemplate: planForm.fileNameTemplate,
    });
    const data = res.data || {};
    lastBatchId.value = data.batchId || '';
    rollbackBatchId.value = data.batchId || '';
    message.success(`执行完成：成功 ${data.succeeded || 0}，失败 ${data.failed || 0}`);
    if (data.failed > 0) {
      Modal.warning({
        title: '部分条目执行失败',
        content: (data.items || [])
          .filter((x: any) => !x.success)
          .slice(0, 10)
          .map((x: any) => `${x.title || x.videoId}：${x.message}`)
          .join('；'),
      });
    }
    await Promise.all([loadPlan(), loadOverview()]);
  } catch (err: any) {
    message.error(err?.message || '执行失败');
  } finally {
    applying.value = false;
  }
}

async function rollback() {
  rollingBack.value = true;
  try {
    const res: any = await http.request<string, any>('/api/library/rollback', 'post_json', {
      batchId: rollbackBatchId.value,
    });
    const data = res.data || {};
    message.success(`回滚完成：成功 ${data.succeeded || 0}，失败 ${data.failed || 0}`);
    await Promise.all([loadPlan(), loadOverview()]);
  } catch (err: any) {
    message.error(err?.message || '回滚失败');
  } finally {
    rollingBack.value = false;
  }
}

function pollTask(key: string, id: string, onDone?: (task: any) => void) {
  const tick = async () => {
    try {
      const res: any = await http.request<string, any>('/api/library/tasks/' + id, 'get');
      const task = res.data;
      if (!task) {
        return;
      }
      runningTasks[key] = task;
      if (task.status === 'running') {
        taskTimers[key] = setTimeout(tick, 1500);
        return;
      }
      http.request<string, any>('/api/library/tasks/' + id + '/ack', 'post_json', {}).catch(() => null);
      onDone?.(task);
    } catch {
      taskTimers[key] = setTimeout(tick, 4000);
    }
  };
  tick();
}

async function runTask(key: string, url: string, body: any, onDone?: (task: any) => void) {
  try {
    const res: any = await http.request<string, any>(url, 'post_json', body || {});
    if (res.code !== 0 || !res.data) {
      message.error(res.message || '任务启动失败');
      onDone?.({ status: 'failed', message: res.message || '任务启动失败' });
      return;
    }
    const task = res.data;
    runningTasks[key] = task;
    message.info((task.title || '任务') + ' 已在后台开始，可以继续其它操作');
    pollTask(key, task.id, onDone);
  } catch (err: any) {
    message.error(err?.message || '任务启动失败');
    onDone?.({ status: 'failed', message: err?.message || '任务启动失败' });
  }
}

function showTaskResult(task: any, key: string) {
  if (task.status !== 'done') {
    Modal.error({ title: (task.title || '任务') + ' 失败', content: task.message || '请查看 docker 日志' });
    return null;
  }
  try {
    return JSON.parse(task.resultJson || '{}');
  } catch {
    return {};
  }
}

async function scanDuplicates() {
  scanning.value = true;
  await runTask('duplicates', '/api/library/tasks/scan-duplicates', { includePerceptual: scanDeep.value }, (task) => {
    scanning.value = false;
    const data = showTaskResult(task, 'duplicates');
    if (!data) return;
    duplicateScan.value = data;
    duplicateGroups.value = data.groups || [];
    Object.keys(keepSelections).forEach((key) => delete keepSelections[key]);
    for (const group of duplicateGroups.value) {
      keepSelections[group.key] = group.recommendKeepVideoId || group.items?.[0]?.videoId || '';
    }
  });
}

function confirmCleanAll() {
  const groups = duplicateGroups.value
    .map((group) => ({
      keepVideoId: keepSelections[group.key],
      removeVideoIds: (group.items || [])
        .map((x: any) => x.videoId)
        .filter((id: string) => id !== keepSelections[group.key]),
    }))
    .filter((group) => group.keepVideoId && group.removeVideoIds.length > 0);

  if (!groups.length) {
    message.info('没有可清理的组');
    return;
  }

  const total = groups.reduce((sum, group) => sum + group.removeVideoIds.length, 0);
  Modal.confirm({
    title: '确认清理重复项',
    content: `将把 ${total} 条非保留作品的目录移入回收站（.library_recycle，可恢复），删除对应记录并登记抑制。确认继续？`,
    okText: '确认清理',
    okType: 'danger',
    cancelText: '取消',
    onOk: async () => {
      cleaning.value = true;
      try {
        const res: any = await http.request<string, any>('/api/library/duplicates/clean', 'post_json', { groups });
        const data = res.data || {};
        message.success(`清理完成：成功 ${data.cleaned || 0}，跳过 ${data.skipped || 0}，失败 ${data.failed || 0}`);
        await loadOverview();
        await scanDuplicates();
      } catch (err: any) {
        message.error(err?.message || '清理失败');
      } finally {
        cleaning.value = false;
      }
    },
  });
}

async function loadSettings() {
  try {
    const res: any = await http.request<string, any>('/api/library/settings', 'get');
    const data = res.data || {};
    Object.assign(settings, data);
    Object.assign(settingsForm, {
      unifiedRootEnabled: data.unifiedRootEnabled ?? false,
      unifiedRootPath: data.unifiedRootPath || '/app/all',
      layout: data.layout || 'author',
      savePathPriority: data.savePathPriority || 'root',
      preferRemarkForNaming: data.preferRemarkForNaming ?? false,
      recyclePath: data.recyclePath || '',
    });
    settingStatus.value = data.rootStatus || null;
  } catch (err: any) {
    message.error(err?.message || '加载下载设置失败');
  }
}

async function saveSettings() {
  savingSetting.value = true;
  try {
    const res: any = await http.request<string, any>('/api/library/settings', 'post_json', {
      unifiedRootEnabled: settingsForm.unifiedRootEnabled,
      unifiedRootPath: settingsForm.unifiedRootPath,
      layout: settingsForm.layout,
      savePathPriority: settingsForm.savePathPriority,
      preferRemarkForNaming: settingsForm.preferRemarkForNaming,
      recyclePath: settingsForm.recyclePath,
    });
    if (res.code !== 0) {
      message.error(res.message || '保存失败');
      return;
    }
    message.success('设置已保存，下次同步任务生效');
    await loadSettings();
  } catch (err: any) {
    message.error(err?.message || '保存失败');
  } finally {
    savingSetting.value = false;
  }
}

async function startMigrate() {
  await runTask('migrate', '/api/library/tasks/migrate', {}, async (task) => {
    const data = showTaskResult(task, 'migrate');
    if (data) {
      message.success(`历史迁移完成：成功 ${data.succeeded || 0}，失败 ${data.failed || 0}（批次 ${data.batchId || ''}）`);
      await loadOverview();
    }
  });
}

async function scanMissing() {
  scanningMissing.value = true;
  try {
    const unix = Date.now();
    const res: any = await http.request<string, any>('/api/library/missing/scan?t=' + unix, 'get');
    missingScan.value = res.data || null;
  } catch (err: any) {
    message.error(err?.message || '扫描缺失记录失败');
  } finally {
    scanningMissing.value = false;
  }
}

function confirmCleanMissing() {
  const scan = missingScan.value;
  if (!scan || !scan.missingCount) return;
  const doClean = (confirmed: boolean) => {
    Modal.confirm({
      title: '确认清理缺失记录',
      content: `将删除 ${scan.missingCount} 条缺失记录并登记抑制（不移动文件），之后可在回收站恢复。删除前会保存记录快照。`,
      okText: '确认清理',
      okType: 'danger',
      cancelText: '取消',
      onOk: async () => {
        await runTask('missing-clean', '/api/library/tasks/clean-missing', { all: true, confirmed }, async (task) => {
          const data = showTaskResult(task, 'missing-clean');
          if (data) {
            message.success(data.message || `清理完成：${data.cleaned || 0} 条（批次 ${data.batchId || ''}）`);
            await Promise.all([scanMissing(), loadOverview()]);
          }
        });
      },
    });
  };
  if ((scan.ratio || 0) > 0.3) {
    Modal.confirm({
      title: '缺失比例超过三成，请先核对',
      content: `当前缺失 ${scan.missingCount} / ${scan.totalVideos} 条（约 ${Math.round((scan.ratio || 0) * 100)}%）。这通常是挂载盘未挂上、或搬家后文件路径没对上造成的。请确认磁盘挂载正常、文件确实丢失后再继续。`,
      okText: '我已核对，继续',
      okType: 'danger',
      cancelText: '取消',
      onOk: () => doClean(true),
    });
  } else {
    doClean(false);
  }
}

async function queryVideos(pageIndex = batchFilters.pageIndex) {
  batchFilters.pageIndex = pageIndex;
  querying.value = true;
  try {
    const res: any = await http.request<string, any>('/api/library/videos/query', 'post_json', {
      keyword: batchFilters.keyword,
      type: batchFilters.type,
      dateFrom: batchFilters.dateFrom || null,
      dateTo: batchFilters.dateTo || null,
      onlyMissing: batchFilters.onlyMissing,
      pageIndex: batchFilters.pageIndex,
      pageSize: batchFilters.pageSize,
    });
    Object.assign(videoPage, res.data || { total: 0, items: [] });
    batchSelection.value = [];
  } catch (err: any) {
    message.error(err?.message || '查询失败');
  } finally {
    querying.value = false;
  }
}

function onVideoTableChange(pagination: any) {
  if (pagination.pageSize !== batchFilters.pageSize) {
    batchFilters.pageSize = pagination.pageSize;
    queryVideos(1);
  } else {
    queryVideos(pagination.current);
  }
}

function batchSelectChange(keys: string[]) {
  batchSelection.value = keys;
}

async function batchDelete() {
  const ids = [...batchSelection.value];
  if (!ids.length) return;
  await runTask('batch-delete', '/api/library/tasks/batch-delete', { videoIds: ids }, async (task) => {
    const data = showTaskResult(task, 'batch-delete');
    if (data) {
      message.success(data.message || `批量删除完成：${data.cleaned || 0} 条（批次 ${data.batchId || ''}）`);
      await Promise.all([queryVideos(1), loadOverview()]);
    }
  });
}

async function loadRecycle() {
  loadingRecycle.value = true;
  try {
    const query = `includeRestored=${recycleIncludeRestored.value}` + (recycleBatch.value ? `&batchId=${encodeURIComponent(recycleBatch.value)}` : '');
    const res: any = await http.request<string, any>('/api/library/recycle?' + query, 'get');
    recycle.value = res.data || null;
  } catch (err: any) {
    message.error(err?.message || '加载回收站失败');
  } finally {
    loadingRecycle.value = false;
  }
}

async function restoreOne(record: any) {
  try {
    const res: any = await http.request<string, any>('/api/library/recycle/restore', 'post_json', { ids: [record.id] });
    const data = res.data || {};
    if (data.restored > 0) {
      message.success('已恢复');
    } else {
      message.warning((data.items || [])[0]?.message || '该条目无法恢复');
    }
    await Promise.all([loadRecycle(), loadOverview()]);
  } catch (err: any) {
    message.error(err?.message || '恢复失败');
  }
}

async function restoreAllInList() {
  const ids = restorableItems.value.map((x: any) => x.id);
  if (!ids.length) return;
  try {
    const res: any = await http.request<string, any>('/api/library/recycle/restore', 'post_json', { ids });
    const data = res.data || {};
    message.success(`恢复完成：成功 ${data.restored || 0}，跳过 ${data.skipped || 0}，失败 ${data.failed || 0}`);
    await Promise.all([loadRecycle(), loadOverview()]);
  } catch (err: any) {
    message.error(err?.message || '恢复失败');
  }
}

async function autoMatchRestore() {
  autoMatching.value = true;
  try {
    const res: any = await http.request<string, any>('/api/library/recycle/auto-match', 'post_json', {});
    const data = res.data || {};
    message.success(`一键匹配恢复：恢复 ${data.restored || 0}，未匹配 ${data.skipped || 0}，失败 ${data.failed || 0}`);
    await Promise.all([loadRecycle(), loadOverview()]);
  } catch (err: any) {
    message.error(err?.message || '一键匹配恢复失败');
  } finally {
    autoMatching.value = false;
  }
}

onMounted(async () => {
  loadOverview();
  loadRenames();
  loadSettings();
  loadRecycle();
  queryVideos(1);
});
</script>

<style scoped>
.library-page {
  padding: 4px 0 24px;
}
.library-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 14px;
}
.library-head h2 {
  margin: 0 0 6px;
  font-size: 22px;
  font-weight: 600;
}
.library-head p {
  margin: 0;
  color: #667284;
  font-size: 13px;
}
.stat-row {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 12px;
  margin-bottom: 12px;
}
.stat-card {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 12px 14px;
  border: 1px solid #e8edf3;
  border-radius: 10px;
  background: #fff;
}
.stat-card span {
  color: #7b8798;
  font-size: 12px;
}
.stat-card b {
  font-size: 20px;
  font-weight: 600;
  color: #1d2939;
}
.stat-card.warn b {
  color: #d46b08;
}
.task-bar {
  margin-bottom: 10px;
  padding: 8px 12px;
  border: 1px solid #e6f0ff;
  border-radius: 8px;
  background: #f5f9ff;
}
.task-line {
  display: flex;
  align-items: center;
  gap: 10px;
  font-size: 12px;
  color: #48566a;
  line-height: 24px;
}
.task-title {
  font-weight: 600;
}
.task-progress {
  color: #1677ff;
}
.task-msg {
  color: #8a95a5;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.form-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  margin: 12px 0;
}
.form-label {
  color: #5a6677;
  font-size: 13px;
  min-width: 96px;
}
.form-tip {
  color: #8a95a5;
  font-size: 12px;
}
.warn-text {
  color: #cf1322;
}
.plan-summary {
  margin-bottom: 8px;
  color: #48566a;
  font-size: 13px;
}
.batch-tip {
  margin-left: 12px;
  color: #8a95a5;
}
.root-states {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin: 8px 0;
}
.library-table {
  margin-top: 8px;
}
.dup-group {
  margin-top: 12px;
  border: 1px solid #e8edf3;
  border-radius: 10px;
  background: #fff;
  overflow: hidden;
}
.dup-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 12px;
  background: #f7f9fc;
  border-bottom: 1px solid #eef2f7;
}
.dup-reason {
  color: #48566a;
  font-size: 13px;
}
.dup-items {
  display: flex;
  flex-direction: column;
}
.dup-item {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 8px 12px;
  border-bottom: 1px solid #f2f5f9;
  font-size: 13px;
  cursor: pointer;
}
.dup-item:last-child {
  border-bottom: none;
}
.dup-title {
  min-width: 180px;
  max-width: 260px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: #1d2939;
}
.dup-meta {
  min-width: 220px;
  color: #667284;
  font-size: 12px;
}
.dup-detail {
  color: #1677ff;
  font-size: 12px;
}
.dup-path {
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: #8a95a5;
  font-size: 12px;
}
.dup-missing {
  color: #cf1322;
  font-size: 12px;
}
.dup-keep {
  color: #1677ff;
  font-size: 12px;
  font-weight: 600;
}
</style>
