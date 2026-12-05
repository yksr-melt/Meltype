// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.ComponentName
import android.content.Context

/** Daily best-effort cleanup, including when the keyboard has not been opened recently. */
class ClipboardCleanupJob : JobService() {
    override fun onStartJob(params: JobParameters): Boolean {
        val access = ClipboardAccess.get(this)
        // 旧版の履歴があるか、期限切れの行を削除する前に確定する。
        access.initialize()
        access.execute {
            try {
                access.core.prune()
            } finally {
                jobFinished(params, false)
            }
        }
        return true
    }

    override fun onStopJob(params: JobParameters): Boolean = true

    companion object {
        private const val JOB_ID = 0x4D434C50
        fun ensureScheduled(context: Context) {
            val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
            if (scheduler.getPendingJob(JOB_ID) != null) return
            val info = JobInfo.Builder(JOB_ID, ComponentName(context, ClipboardCleanupJob::class.java))
                .setPeriodic(24L * 60L * 60L * 1000L)
                .setPersisted(true)
                .build()
            scheduler.schedule(info)
        }
    }
}
