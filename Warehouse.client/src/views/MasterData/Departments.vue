<script setup lang="ts">
import MasterDataCrudPage from '@/components/masterData/MasterDataCrudPage.vue'
const config =
{
  basePath: '/endpoint/master-data/departments',
  routePath: '/dashboard/master-data/departments',
  singularLabel: 'واحد',
  pluralLabel: 'واحدها',
  pageDescription: 'تعریف واحدهای دریافت‌کننده و تحویل‌دهنده کالا',
  icon: 'las la-building',
  quickSearchPlaceholder: 'جستجو در عنوان و توضیحات…',
  fields: [
    {
      key: 'title',
      label: 'عنوان',
      placeholder: 'عنوان واحد را وارد کنید'
    },
    {
      key: 'description',
      label: 'توضیحات',
      placeholder: 'توضیحات واحد',
      type: 'textarea' as const,
      sortable: false
    },
  ]
}
</script>
<template>
  <MasterDataCrudPage :config="config" />
</template>
